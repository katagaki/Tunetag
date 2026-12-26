//
//  EditorWindowController.swift
//  Tunetag
//

import AppKit
import TipKit

final class EditorWindowController: NSWindowController, NSWindowDelegate {

    private(set) var session: EditorSession?
    private(set) var splitViewController: EditorSplitViewController?
    var onClose: (() -> Void)?
    /// Asks to open dropped files, in this window or in a new one.
    var onOpen: ((_ urls: [URL], _ inThisWindow: Bool) -> Void)?
    var onRequestOpen: (() -> Void)?
    private var accessedURLs: [URL] = []
    private let includeSubfoldersTip = IncludeSubfoldersTip()
    private var tipPopover: TipNSPopover?
    private var tipTask: Task<Void, Never>?
    private var includeSubfoldersObserver: NSObjectProtocol?

    init(session: EditorSession? = nil) {
        self.session = session
        let contentViewController: NSViewController
        if let session {
            // Bookmarked URLs only open up to the sandbox once asked to.
            accessedURLs = session.openedURLs.filter { $0.startAccessingSecurityScopedResource() }
            let split = EditorSplitViewController(session: session)
            splitViewController = split
            contentViewController = split
        } else {
            contentViewController = EmptySessionViewController()
        }
        let window = NSWindow(contentViewController: contentViewController)
        window.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
        window.title = session?.title ?? "Tunetag"
        window.toolbarStyle = .unified
        window.setContentSize(NSSize(width: 1180, height: 720))
        window.minSize = NSSize(width: 900, height: 480)
        window.setFrameAutosaveName("EditorWindow")
        super.init(window: window)
        window.delegate = self
        if session != nil {
            window.toolbar = makeToolbar()
            connectSplitViewController()
            observeIncludeSubfolders()
            observeIncludeSubfoldersTip()
        } else if let emptyController = contentViewController as? EmptySessionViewController {
            connectEmptyViewController(emptyController)
        }
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    /// Shows another session in this window, in place of the current one.
    func replace(with newSession: EditorSession) {
        guard let window else { return }
        accessedURLs.forEach { $0.stopAccessingSecurityScopedResource() }
        session = newSession
        accessedURLs = newSession.openedURLs.filter { $0.startAccessingSecurityScopedResource() }
        let frame = window.frame
        let split = EditorSplitViewController(session: newSession)
        splitViewController = split
        window.contentViewController = split
        if window.toolbar == nil {
            window.toolbar = makeToolbar()
        }
        window.setFrame(frame, display: true)
        window.title = newSession.title
        window.subtitle = ""
        window.isDocumentEdited = false
        connectSplitViewController()
        observeIncludeSubfolders()
        observeIncludeSubfoldersTip()
    }

    private func connectEmptyViewController(_ controller: EmptySessionViewController) {
        controller.onSelectFolder = { [weak self] in
            self?.onRequestOpen?()
        }
        controller.onDrop = { [weak self] urls in
            self?.onOpen?(urls, true)
        }
    }

    private func connectSplitViewController() {
        splitViewController?.onDirtyChange = { [weak window] isDirty in
            window?.isDocumentEdited = isDirty
        }
        splitViewController?.onDrop = { [weak self] urls in
            self?.askWhereToOpen(urls)
        }
    }

    private func observeIncludeSubfolders() {
        guard includeSubfoldersObserver == nil else { return }
        includeSubfoldersObserver = NotificationCenter.default.addObserver(
            forName: .includeSubfoldersDidChange, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                let included = Preferences.includesSubfolders
                self.includeSubfoldersGroup?.setSelected(included, at: 0)
                if included {
                    self.includeSubfoldersTip.invalidate(reason: .actionPerformed)
                    self.tipPopover?.close()
                    self.tipPopover = nil
                }
            }
        }
    }

    private func observeIncludeSubfoldersTip() {
        tipTask?.cancel()
        tipTask = Task { [weak self] in
            guard let self else { return }
            for await status in includeSubfoldersTip.statusUpdates {
                guard !Task.isCancelled else { return }
                switch status {
                case .available:
                    showIncludeSubfoldersTip()
                case .invalidated:
                    tipPopover?.close()
                    tipPopover = nil
                case .pending:
                    break
                @unknown default:
                    break
                }
            }
        }
    }

    private func showIncludeSubfoldersTip() {
        guard tipPopover == nil,
              let window, window.isVisible,
              let item = includeSubfoldersGroup else { return }
        let popover = TipNSPopover(includeSubfoldersTip)
        popover.show(relativeTo: item)
        tipPopover = popover
    }

    private func askWhereToOpen(_ urls: [URL]) {
        guard let window, window.attachedSheet == nil else { return }
        let alert = NSAlert()
        alert.messageText = urls.count == 1
            ? String(format: MacText.string("Drop.Title.One"), urls[0].lastPathComponent)
            : String(format: MacText.string("Drop.Title.Many"), urls.count)
        alert.informativeText = window.isDocumentEdited
            ? MacText.string("Drop.Message.Unsaved")
            : MacText.string("Drop.Message")
        alert.addButton(withTitle: MacText.string("Drop.NewWindow"))
        alert.addButton(withTitle: MacText.string("Drop.ThisWindow"))
        alert.addButton(withTitle: MacText.shared("Shared.Cancel"))
        alert.beginSheetModal(for: window) { [weak self] response in
            switch response {
            case .alertFirstButtonReturn: self?.onOpen?(urls, false)
            case .alertSecondButtonReturn: self?.onOpen?(urls, true)
            default: break
            }
        }
    }

    var hasPendingEdits: Bool {
        splitViewController?.inspectorModel.hasPendingEdits ?? false
    }

    func confirmLeavingEdits() async -> Bool {
        guard hasPendingEdits, let splitViewController else { return true }
        window?.makeKeyAndOrderFront(nil)
        return await splitViewController.confirmLeavingEdits()
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        guard hasPendingEdits else { return true }
        Task {
            if await confirmLeavingEdits() {
                sender.close()
            }
        }
        return false
    }

    func windowWillClose(_ notification: Notification) {
        tipTask?.cancel()
        tipTask = nil
        tipPopover?.close()
        tipPopover = nil
        if let includeSubfoldersObserver {
            NotificationCenter.default.removeObserver(includeSubfoldersObserver)
            self.includeSubfoldersObserver = nil
        }
        accessedURLs.forEach { $0.stopAccessingSecurityScopedResource() }
        accessedURLs = []
        onClose?()
    }

    @objc func saveDocument(_ sender: Any?) {
        splitViewController?.inspectorModel.save()
    }

    @objc func lookUpTagsOnline(_ sender: Any?) {
        guard let splitViewController else { return }
        if splitViewController.splitViewItems.last?.isCollapsed == true {
            splitViewController.toggleInspector(sender)
        }
        splitViewController.inspectorModel.requestOnlineLookup()
    }

    @objc func showAsGrid(_ sender: Any?) {
        setViewMode(.grid)
    }

    @objc func showAsList(_ sender: Any?) {
        setViewMode(.list)
    }

    @objc func toggleIncludeSubfolders(_ sender: Any?) {
        Preferences.includesSubfolders.toggle()
    }

    @objc func toggleExtendedTags(_ sender: Any?) {
        Preferences.showsExtendedTags.toggle()
    }

    @objc func changeViewMode(_ sender: NSToolbarItemGroup) {
        setViewMode(sender.selectedIndex == 0 ? .grid : .list)
    }

    private func setViewMode(_ mode: BrowserViewMode) {
        splitViewController?.browserViewController.viewMode = mode
        viewModeGroup?.selectedIndex = mode == .grid ? 0 : 1
    }

    var viewModeGroup: NSToolbarItemGroup? {
        window?.toolbar?.items.first { $0.itemIdentifier == .viewMode } as? NSToolbarItemGroup
    }

    var includeSubfoldersGroup: NSToolbarItemGroup? {
        window?.toolbar?.items.first { $0.itemIdentifier == .includeSubfolders } as? NSToolbarItemGroup
    }
}

extension EditorWindowController: NSMenuItemValidation {

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        guard let splitViewController else {
            return false
        }
        let mode = splitViewController.browserViewController.viewMode
        switch menuItem.action {
        case #selector(saveDocument(_:)):
            return splitViewController.inspectorModel.canSave
        case #selector(lookUpTagsOnline(_:)):
            return splitViewController.inspectorModel.canLookUpOnline
        case #selector(showAsGrid(_:)):
            menuItem.state = mode == .grid ? .on : .off
        case #selector(showAsList(_:)):
            menuItem.state = mode == .list ? .on : .off
        case #selector(toggleIncludeSubfolders(_:)):
            menuItem.state = Preferences.includesSubfolders ? .on : .off
        case #selector(toggleExtendedTags(_:)):
            menuItem.state = Preferences.showsExtendedTags ? .on : .off
        default:
            break
        }
        return true
    }
}
