//
//  EditorSplitViewController.swift
//  Tunetag
//

import AppKit
import SwiftUI

final class EditorSplitViewController: NSSplitViewController {

    let session: EditorSession
    let sidebarViewController: SidebarViewController
    let browserViewController = BrowserViewController()
    let inspectorModel = TagInspectorModel()
    var onDirtyChange: ((Bool) -> Void)?
    var onDrop: (([URL]) -> Void)?
    private var shownNode: SidebarNode?
    private var includeSubfoldersObserver: NSObjectProtocol?
    private var showExtendedTagsObserver: NSObjectProtocol?

    init(session: EditorSession) {
        self.session = session
        sidebarViewController = SidebarViewController(session: session)
        super.init(nibName: nil, bundle: nil)
        let dropView = FileDropSplitView()
        dropView.onDrop = { [weak self] urls in
            self?.onDrop?(urls)
        }
        splitView = dropView
        if case .folder(let url) = session {
            browserViewController.rootFolder = url
        }
        sidebarViewController.onSelect = { [weak self] node in
            self?.select(node)
        }
        includeSubfoldersObserver = NotificationCenter.default.addObserver(
            forName: .includeSubfoldersDidChange, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, let node = self.shownNode else { return }
                self.browserViewController.show(node.kind, keepingSelection: true)
            }
        }
        showExtendedTagsObserver = NotificationCenter.default.addObserver(
            forName: .showExtendedTagsDidChange, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.inspectorModel.showsExtendedTags = Preferences.showsExtendedTags
            }
        }
        browserViewController.onSelectionChange = { [weak self] files in
            self?.inspectorModel.select(files)
        }
        browserViewController.onHasHiddenSubfoldersChange = { hasHiddenSubfolders in
            IncludeSubfoldersTip.hasHiddenSubfolders = hasHiddenSubfolders
        }
        browserViewController.hasPendingEdits = { [weak self] in
            self?.inspectorModel.hasPendingEdits ?? false
        }
        browserViewController.confirmLeavingEdits = { [weak self] in
            await self?.confirmLeavingEdits() ?? true
        }
        inspectorModel.onSave = { [weak self] files in
            self?.browserViewController.refreshTags(of: files)
        }
        inspectorModel.onDirtyChange = { [weak self] isDirty in
            self?.onDirtyChange?(isDirty)
        }
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override func viewDidLoad() {
        super.viewDidLoad()
        let sidebarItem = NSSplitViewItem(sidebarWithViewController: sidebarViewController)
        sidebarItem.minimumThickness = 180
        sidebarItem.maximumThickness = 360
        sidebarItem.canCollapse = true
        if case .files = session {
            sidebarItem.isCollapsed = true
        }
        let contentItem = NSSplitViewItem(viewController: browserViewController)
        contentItem.minimumThickness = 360
        let inspectorHost = NSHostingController(rootView: TagInspectorView(model: inspectorModel))
        inspectorHost.sizingOptions = []
        let inspectorItem = NSSplitViewItem(inspectorWithViewController: inspectorHost)
        inspectorItem.minimumThickness = 300
        inspectorItem.maximumThickness = 440
        inspectorItem.canCollapse = true
        addSplitViewItem(sidebarItem)
        addSplitViewItem(contentItem)
        addSplitViewItem(inspectorItem)
    }

    override func viewDidAppear() {
        super.viewDidAppear()
        sidebarViewController.selectInitialNode()
    }

    private func select(_ node: SidebarNode) {
        guard inspectorModel.hasPendingEdits, let shownNode else {
            show(node)
            return
        }
        Task {
            if await confirmLeavingEdits() {
                show(node)
            } else {
                sidebarViewController.restoreSelection(to: shownNode)
            }
        }
    }

    private func show(_ node: SidebarNode) {
        shownNode = node
        browserViewController.show(node.kind)
        view.window?.subtitle = node.isRoot ? "" : node.title
    }

    /// Asks whether to save unsaved edits, and returns whether they can be left behind.
    func confirmLeavingEdits() async -> Bool {
        if inspectorModel.isSaving {
            guard await inspectorModel.waitForWriting() else { return false }
        }
        guard inspectorModel.isDirty else { return true }
        guard let window = view.window, window.attachedSheet == nil else { return false }
        let alert = NSAlert()
        alert.messageText = MacText.string("Unsaved.Title")
        alert.informativeText = MacText.string("Unsaved.Message")
        alert.addButton(withTitle: MacText.shared("Shared.Save")).isEnabled = inspectorModel.canSave
        alert.addButton(withTitle: MacText.shared("Shared.Cancel")).keyEquivalent = "\u{1b}"
        let discardButton = alert.addButton(withTitle: MacText.string("Unsaved.DontSave"))
        discardButton.hasDestructiveAction = true
        discardButton.keyEquivalent = "d"
        discardButton.keyEquivalentModifierMask = .command
        switch await alert.beginSheetModal(for: window) {
        case .alertFirstButtonReturn:
            return await inspectorModel.saveAndWait()
        case .alertThirdButtonReturn:
            inspectorModel.discardEdits()
            return true
        default:
            return false
        }
    }
}
