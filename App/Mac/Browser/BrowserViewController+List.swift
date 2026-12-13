//
//  BrowserViewController+List.swift
//  Tunetag
//

import AppKit

extension BrowserViewController: NSTableViewDataSource, NSTableViewDelegate {

    func configureList() {
        tableView.style = .fullWidth
        tableView.usesAlternatingRowBackgroundColors = true
        tableView.allowsMultipleSelection = true
        tableView.allowsColumnReordering = false
        tableView.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        tableView.dataSource = self
        tableView.delegate = self
        tableView.menu = makeContextMenu()
        rebuildColumns()
    }

    func rebuildColumns() {
        for column in tableView.tableColumns {
            tableView.removeTableColumn(column)
        }
        for listColumn in ListColumnPreferences.shared.visibleColumns {
            let column = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(listColumn.rawValue))
            column.title = listColumn.title
            column.width = listColumn.defaultWidth
            column.minWidth = 44
            column.sortDescriptorPrototype = NSSortDescriptor(key: listColumn.rawValue, ascending: true)
            if listColumn.isNumeric {
                column.headerCell.alignment = .right
            }
            tableView.addTableColumn(column)
        }
        tableView.sortDescriptors = tableView.sortDescriptors.filter { descriptor in
            tableView.tableColumns.contains { $0.identifier.rawValue == descriptor.key }
        }
    }

    func reloadListValues() {
        guard tableView.numberOfRows > 0 else { return }
        let fileRows = IndexSet(listRows.indices.filter {
            if case .file = listRows[$0] { return true }
            return false
        })
        guard !fileRows.isEmpty else { return }
        tableView.reloadData(
            forRowIndexes: fileRows,
            columnIndexes: IndexSet(integersIn: 0..<tableView.numberOfColumns)
        )
    }

    func numberOfRows(in tableView: NSTableView) -> Int {
        listRows.count
    }

    func tableView(_ tableView: NSTableView, isGroupRow row: Int) -> Bool {
        if case .header = listRows[row] { return true }
        return false
    }

    func tableView(_ tableView: NSTableView, shouldSelectRow row: Int) -> Bool {
        if case .header = listRows[row] { return false }
        return true
    }

    func tableView(_ tableView: NSTableView, heightOfRow row: Int) -> CGFloat {
        if case .header = listRows[row] { return 26 }
        return tableView.rowHeight
    }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        switch listRows[row] {
        case .header(let title):
            let identifier = NSUserInterfaceItemIdentifier("BrowserListGroupCell")
            let cell = tableView.makeView(withIdentifier: identifier, owner: self) as? NSTableCellView
                ?? makeGroupCell(identifier: identifier)
            cell.textField?.stringValue = title
            return cell
        case .file(let fileIndex):
            guard let tableColumn, let listColumn = ListColumn(rawValue: tableColumn.identifier.rawValue) else {
                return nil
            }
            let cell = tableView.makeView(withIdentifier: tableColumn.identifier, owner: self) as? NSTableCellView
                ?? makeCell(identifier: tableColumn.identifier)
            cell.textField?.stringValue = value(for: listColumn, of: files[fileIndex])
            cell.textField?.alignment = listColumn.isNumeric ? .right : .natural
            cell.textField?.lineBreakMode = listColumn == .folder ? .byTruncatingMiddle : .byTruncatingTail
            return cell
        }
    }

    func tableViewSelectionDidChange(_ notification: Notification) {
        let selectedFileIndices = IndexSet(tableView.selectedRowIndexes.compactMap { fileIndex(forListRow: $0) })
        updateSelection(selectedFileIndices)
    }

    func tableView(_ tableView: NSTableView, sortDescriptorsDidChange oldDescriptors: [NSSortDescriptor]) {
        resortKeepingSelection()
    }

    /// Tag values arrive in chunks. A list sorted by a tag column is sorted again once they've all arrived.
    func tagsDidLoad(isComplete: Bool) {
        if isComplete, let column = sortColumn, column != .fileName, column != .folder {
            resortKeepingSelection()
        } else {
            reloadListValues()
        }
    }

    func value(for column: ListColumn, of file: FSFile) -> String {
        switch column {
        case .fileName: file.name
        case .folder: folderPath(of: file)
        default: tagCache.value(for: column, of: file)
        }
    }

    /// Sorts by the clicked column. Sorting by folder orders by folder, then file name,
    /// and ties in other columns fall back to that order too.
    func sortedFiles(_ input: [FSFile]) -> [FSFile] {
        guard let descriptor = tableView.sortDescriptors.first, let column = sortColumn else { return input }
        let keys = input.map { file in
            (
                file,
                column == .folder || column.isDate ? "" : value(for: column, of: file),
                column.isDate ? tagCache.date(for: column, of: file) ?? .distantPast : .distantPast,
                (file.path as NSString).pathComponents
            )
        }
        return keys.sorted { lhs, rhs in
            var order = lhs.2 == rhs.2 ? lhs.1.localizedStandardCompare(rhs.1) : (lhs.2 < rhs.2 ? .orderedAscending : .orderedDescending)
            if order == .orderedSame {
                order = AudioFileLister.pathOrder(lhs.3, rhs.3)
            }
            return descriptor.ascending ? order == .orderedAscending : order == .orderedDescending
        }.map(\.0)
    }

    private var sortColumn: ListColumn? {
        tableView.sortDescriptors.first?.key.flatMap(ListColumn.init)
    }

    private func resortKeepingSelection() {
        let selectedFiles = selection.map { files[$0] }
        rebuildSections()
        tableView.reloadData()
        collectionView.reloadData()
        replaceSelection(IndexSet(selectedFiles.compactMap { files.firstIndex(of: $0) }))
    }

    /// The file's folder, starting from the opened folder's name, or the full path for files opened on their own.
    private func folderPath(of file: FSFile) -> String {
        let folder = URL(filePath: file.path).deletingLastPathComponent()
        guard let rootFolder else { return folder.path(percentEncoded: false) }
        let rootComponents = rootFolder.pathComponents
        let folderComponents = folder.pathComponents
        guard folderComponents.starts(with: rootComponents) else { return folder.path(percentEncoded: false) }
        return folderComponents.dropFirst(rootComponents.count - 1).joined(separator: "/")
    }

    private func makeGroupCell(identifier: NSUserInterfaceItemIdentifier) -> NSTableCellView {
        let cell = NSTableCellView()
        cell.identifier = identifier
        let iconView = NSImageView()
        iconView.image = NSImage(systemSymbolName: "folder", accessibilityDescription: nil)
        iconView.contentTintColor = .secondaryLabelColor
        iconView.symbolConfiguration = .init(pointSize: 12, weight: .medium)
        let label = NSTextField(labelWithString: "")
        label.font = .systemFont(ofSize: 12, weight: .semibold)
        label.textColor = .secondaryLabelColor
        label.lineBreakMode = .byTruncatingMiddle
        for subview in [iconView, label] {
            subview.translatesAutoresizingMaskIntoConstraints = false
            cell.addSubview(subview)
        }
        cell.imageView = iconView
        cell.textField = label
        NSLayoutConstraint.activate([
            iconView.leadingAnchor.constraint(equalTo: cell.leadingAnchor, constant: 6),
            iconView.centerYAnchor.constraint(equalTo: cell.centerYAnchor),
            label.leadingAnchor.constraint(equalTo: iconView.trailingAnchor, constant: 6),
            label.trailingAnchor.constraint(lessThanOrEqualTo: cell.trailingAnchor, constant: -6),
            label.centerYAnchor.constraint(equalTo: cell.centerYAnchor)
        ])
        return cell
    }

    private func makeCell(identifier: NSUserInterfaceItemIdentifier) -> NSTableCellView {
        let cell = NSTableCellView()
        cell.identifier = identifier
        let label = NSTextField(labelWithString: "")
        label.lineBreakMode = .byTruncatingTail
        label.translatesAutoresizingMaskIntoConstraints = false
        cell.addSubview(label)
        cell.textField = label
        NSLayoutConstraint.activate([
            label.leadingAnchor.constraint(equalTo: cell.leadingAnchor, constant: 2),
            label.trailingAnchor.constraint(equalTo: cell.trailingAnchor, constant: -2),
            label.centerYAnchor.constraint(equalTo: cell.centerYAnchor)
        ])
        return cell
    }
}
