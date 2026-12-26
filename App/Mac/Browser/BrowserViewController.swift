//
//  BrowserViewController.swift
//  Tunetag
//

import AppKit

struct BrowserSection {
    let title: String
    let folderURL: URL
    let range: Range<Int>
}

enum BrowserListRow {
    case header(String)
    case file(Int)
}

final class BrowserViewController: NSViewController {

    let collectionView = NSCollectionView()
    let tableView = NSTableView()
    let tagCache = TagSummaryCache()
    private let gridScrollView = NSScrollView()
    private let listScrollView = NSScrollView()
    private let emptyLabel = NSTextField(labelWithString: MacText.string("Browser.Empty"))
    private let preparingView = NSStackView()
    private let preparingIndicator = NSProgressIndicator()
    private var columnsObserver: NSObjectProtocol?
    private var scanTask: Task<Void, Never>?
    private var preparingTask: Task<Void, Never>?

    /// Scans that finish sooner than this don't show the preparing indicator, so quick folders don't flicker.
    private static let preparingDelay: Duration = .seconds(1)

    /// The folder the window opened, which the Folder column shows paths relative to.
    var rootFolder: URL?
    private(set) var currentFolderURL: URL?
    private(set) var showsSubfolders = false
    var files: [FSFile] = []
    private(set) var sections: [BrowserSection] = []
    private(set) var listRows: [BrowserListRow] = []
    private(set) var isSectioned = false
    private(set) var selection = IndexSet()
    var isApplyingSelection = false
    var onSelectionChange: (([FSFile]) -> Void)?
    var onHasHiddenSubfoldersChange: ((Bool) -> Void)?
    var hasPendingEdits: (() -> Bool)?
    /// Asks what to do with unsaved edits, and returns whether the selection can change.
    var confirmLeavingEdits: (() async -> Bool)?
    private var requestedFiles: [FSFile]?

    var viewMode: BrowserViewMode = BrowserViewMode(
        rawValue: UserDefaults.standard.string(forKey: Preferences.browserViewModeKey) ?? ""
    ) ?? .grid {
        didSet {
            UserDefaults.standard.set(viewMode.rawValue, forKey: Preferences.browserViewModeKey)
            updateVisibleView()
        }
    }

    override func loadView() {
        let container = NSView()
        configureGrid()
        configureList()
        gridScrollView.documentView = collectionView
        listScrollView.documentView = tableView
        listScrollView.hasHorizontalScroller = true
        emptyLabel.font = .preferredFont(forTextStyle: .title3)
        emptyLabel.textColor = .secondaryLabelColor
        configurePreparingView()
        for subview in [gridScrollView, listScrollView, emptyLabel, preparingView] {
            subview.translatesAutoresizingMaskIntoConstraints = false
            container.addSubview(subview)
        }
        for scrollView in [gridScrollView, listScrollView] {
            scrollView.hasVerticalScroller = true
            scrollView.autohidesScrollers = true
            NSLayoutConstraint.activate([
                scrollView.topAnchor.constraint(equalTo: container.topAnchor),
                scrollView.bottomAnchor.constraint(equalTo: container.bottomAnchor),
                scrollView.leadingAnchor.constraint(equalTo: container.leadingAnchor),
                scrollView.trailingAnchor.constraint(equalTo: container.trailingAnchor)
            ])
        }
        NSLayoutConstraint.activate([
            emptyLabel.centerXAnchor.constraint(equalTo: container.centerXAnchor),
            emptyLabel.centerYAnchor.constraint(equalTo: container.centerYAnchor),
            preparingView.centerXAnchor.constraint(equalTo: container.centerXAnchor),
            preparingView.centerYAnchor.constraint(equalTo: container.centerYAnchor)
        ])
        view = container
        tagCache.onUpdate = { [weak self] isComplete in
            self?.tagsDidLoad(isComplete: isComplete)
        }
        columnsObserver = NotificationCenter.default.addObserver(
            forName: .listColumnsDidChange, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.rebuildColumns()
            }
        }
        updateVisibleView()
    }

    /// Lists a sidebar node's files in the background. Showing another node
    /// cancels the scan, and a scan that runs long shows a preparing indicator.
    /// Reloading the same node keeps the files that are still there selected.
    func show(_ kind: SidebarNode.Kind, keepingSelection: Bool = false) {
        scanTask?.cancel()
        let includesSubfolders = Preferences.includesSubfolders
        if case .folder(let url) = kind {
            currentFolderURL = url
        } else {
            currentFolderURL = nil
        }
        let selectedFiles = keepingSelection ? selection.map { files[$0] } : []
        if !keepingSelection {
            showFiles([], includesSubfolders: includesSubfolders, selecting: [])
        }
        emptyLabel.isHidden = true
        showPreparingAfterDelay()
        scanTask = Task { [weak self] in
            let scan = Task.detached(priority: .userInitiated) { () -> ([URL], Bool) in
                let urls = SidebarNode.fileURLs(of: kind, includingSubfolders: includesSubfolders)
                let hasHiddenSubfolders: Bool
                if !includesSubfolders, case .folder(let url) = kind {
                    hasHiddenSubfolders = !AudioFileLister.subfolderURLs(of: url).isEmpty
                } else {
                    hasHiddenSubfolders = false
                }
                return (urls, hasHiddenSubfolders)
            }
            let (urls, hasHiddenSubfolders) = await withTaskCancellationHandler {
                await scan.value
            } onCancel: {
                scan.cancel()
            }
            guard !Task.isCancelled, let self else { return }
            hidePreparing()
            let newFiles = urls.map(AudioFileLister.file(for:))
            if hasPendingEdits?() == true, !Set(newFiles).isSuperset(of: selectedFiles) {
                guard await confirmLeavingEdits?() == true, !Task.isCancelled else { return }
            }
            showFiles(newFiles, includesSubfolders: includesSubfolders, selecting: selectedFiles)
            onHasHiddenSubfoldersChange?(hasHiddenSubfolders)
        }
    }

    private func showFiles(_ newFiles: [FSFile], includesSubfolders: Bool, selecting selectedFiles: [FSFile]) {
        showsSubfolders = includesSubfolders
        files = newFiles
        rebuildSections()
        let selectedPaths = Set(selectedFiles.map(\.path))
        selection = IndexSet(files.indices.filter { selectedPaths.contains(files[$0].path) })
        collectionView.reloadData()
        tableView.reloadData()
        applySelection()
        emptyLabel.isHidden = !files.isEmpty
        tagCache.load(files)
        onSelectionChange?(selection.map { files[$0] })
    }

    func rebuildSections() {
        guard showsSubfolders, !files.isEmpty else {
            sections = []
            isSectioned = false
            files = sortedFiles(files)
            listRows = files.indices.map(BrowserListRow.file)
            return
        }

        let grouped = Dictionary(grouping: files) { file in
            URL(filePath: file.path).deletingLastPathComponent().standardizedFileURL
        }
        let orderedFolders = grouped.keys.sorted { lhs, rhs in
            AudioFileLister.pathOrder(lhs.pathComponents, rhs.pathComponents) == .orderedAscending
        }

        var flattened: [FSFile] = []
        flattened.reserveCapacity(files.count)
        var builtSections: [BrowserSection] = []
        builtSections.reserveCapacity(orderedFolders.count)

        for folder in orderedFolders {
            guard let groupFiles = grouped[folder] else { continue }
            let start = flattened.count
            let sortedGroup = sortedFiles(groupFiles)
            flattened.append(contentsOf: sortedGroup)
            let range = start..<flattened.count
            builtSections.append(BrowserSection(
                title: sectionTitle(for: folder),
                folderURL: folder,
                range: range
            ))
        }

        files = flattened
        sections = builtSections
        let currentStandardized = currentFolderURL?.standardizedFileURL
        isSectioned = builtSections.count > 1
            || (builtSections.count == 1 && builtSections[0].folderURL != currentStandardized)

        if isSectioned {
            var rows: [BrowserListRow] = []
            rows.reserveCapacity(files.count + builtSections.count)
            for section in builtSections {
                rows.append(.header(section.title))
                for index in section.range {
                    rows.append(.file(index))
                }
            }
            listRows = rows
        } else {
            listRows = files.indices.map(BrowserListRow.file)
        }
    }

    private func sectionTitle(for folderURL: URL) -> String {
        let standardizedFolder = folderURL.standardizedFileURL
        let baseURL = (currentFolderURL ?? rootFolder)?.standardizedFileURL
        if let current = currentFolderURL?.standardizedFileURL, standardizedFolder == current {
            return FileManager.default.displayName(atPath: standardizedFolder.path(percentEncoded: false))
        }
        if let baseURL {
            let baseComponents = baseURL.pathComponents
            let folderComponents = standardizedFolder.pathComponents
            if folderComponents.starts(with: baseComponents), folderComponents.count > baseComponents.count {
                return folderComponents.dropFirst(baseComponents.count).joined(separator: " / ")
            }
        }
        return FileManager.default.displayName(atPath: standardizedFolder.path(percentEncoded: false))
    }

    func fileIndex(for indexPath: IndexPath) -> Int? {
        if isSectioned {
            guard indexPath.section < sections.count else { return nil }
            let range = sections[indexPath.section].range
            let index = range.lowerBound + indexPath.item
            return index < range.upperBound ? index : nil
        }
        return indexPath.item < files.count ? indexPath.item : nil
    }

    func indexPath(forFileIndex index: Int) -> IndexPath? {
        guard index >= 0, index < files.count else { return nil }
        if isSectioned {
            for (sectionIndex, section) in sections.enumerated() where section.range.contains(index) {
                return IndexPath(item: index - section.range.lowerBound, section: sectionIndex)
            }
            return nil
        }
        return IndexPath(item: index, section: 0)
    }

    func fileIndex(forListRow row: Int) -> Int? {
        guard row >= 0, row < listRows.count else { return nil }
        if case .file(let index) = listRows[row] {
            return index
        }
        return nil
    }

    func listRow(forFileIndex index: Int) -> Int? {
        guard isSectioned else {
            return index >= 0 && index < files.count ? index : nil
        }
        for (row, entry) in listRows.enumerated() {
            if case .file(let fileIdx) = entry, fileIdx == index {
                return row
            }
        }
        return nil
    }

    private func configurePreparingView() {
        preparingIndicator.style = .spinning
        preparingIndicator.controlSize = .small
        let label = NSTextField(labelWithString: MacText.string("Browser.Preparing"))
        label.textColor = .secondaryLabelColor
        preparingView.orientation = .horizontal
        preparingView.spacing = 8
        preparingView.addArrangedSubview(preparingIndicator)
        preparingView.addArrangedSubview(label)
        preparingView.isHidden = true
    }

    private func showPreparingAfterDelay() {
        preparingTask?.cancel()
        preparingTask = Task { [weak self] in
            try? await Task.sleep(for: Self.preparingDelay)
            guard !Task.isCancelled, let self else { return }
            preparingView.isHidden = false
            preparingIndicator.startAnimation(nil)
        }
    }

    private func hidePreparing() {
        preparingTask?.cancel()
        preparingIndicator.stopAnimation(nil)
        preparingView.isHidden = true
    }

    func refreshTags(of savedFiles: [FSFile]) {
        tagCache.invalidate(savedFiles, reloading: files)
    }

    /// Records a selection made in either view and mirrors it into the other,
    /// so switching views keeps what's selected.
    func updateSelection(_ newSelection: IndexSet) {
        guard !isApplyingSelection else { return }
        if requestedFiles != nil || hasPendingEdits?() == true {
            requestSelection(newSelection)
            return
        }
        guard newSelection != selection else { return }
        selection = newSelection
        applySelection()
        onSelectionChange?(selection.map { files[$0] })
    }

    /// Waits for the click or drag to finish, since the grid deselects and selects in separate steps.
    private func requestSelection(_ newSelection: IndexSet) {
        let isAlreadyRequested = requestedFiles != nil
        requestedFiles = newSelection.map { files[$0] }
        guard !isAlreadyRequested else { return }
        RunLoop.main.perform(inModes: [.default]) { [weak self] in
            MainActor.assumeIsolated {
                self?.confirmRequestedSelection()
            }
        }
    }

    private func confirmRequestedSelection() {
        Task {
            let isUnchanged = Set(requestedFiles ?? []) == Set(selection.map { files[$0] })
            var canChange = false
            if !isUnchanged {
                canChange = await confirmLeavingEdits?() ?? true
            }
            let newFiles = Set(requestedFiles ?? [])
            requestedFiles = nil
            if canChange {
                updateSelection(IndexSet(files.indices.filter { newFiles.contains(files[$0]) }))
            } else {
                applySelection()
            }
        }
    }

    /// Moves the selection to where the same files now sit, without reloading the inspector.
    func replaceSelection(_ newSelection: IndexSet) {
        selection = newSelection
        applySelection()
    }

    func applySelection() {
        isApplyingSelection = true
        defer { isApplyingSelection = false }
        let indexPaths = Set(selection.compactMap { indexPath(forFileIndex: $0) })
        if collectionView.selectionIndexPaths != indexPaths {
            collectionView.selectionIndexPaths = indexPaths
        }
        let tableRows = IndexSet(selection.compactMap { listRow(forFileIndex: $0) })
        if tableView.selectedRowIndexes != tableRows {
            tableView.selectRowIndexes(tableRows, byExtendingSelection: false)
        }
    }

    private func updateVisibleView() {
        gridScrollView.isHidden = viewMode != .grid
        listScrollView.isHidden = viewMode != .list
        let visibleView: NSView = viewMode == .grid ? collectionView : tableView
        if let window = view.window, window.firstResponder === collectionView || window.firstResponder === tableView {
            window.makeFirstResponder(visibleView)
        }
    }
}
