//
//  BrowserViewController+Grid.swift
//  Tunetag
//

import AppKit

extension BrowserViewController: NSCollectionViewDataSource, NSCollectionViewDelegate, NSCollectionViewDelegateFlowLayout {

    func configureGrid() {
        let layout = NSCollectionViewFlowLayout()
        layout.itemSize = NSSize(width: 112, height: 116)
        layout.minimumInteritemSpacing = 8
        layout.minimumLineSpacing = 12
        layout.sectionInset = NSEdgeInsets(top: 12, left: 16, bottom: 16, right: 16)
        collectionView.collectionViewLayout = layout
        collectionView.isSelectable = true
        collectionView.allowsMultipleSelection = true
        collectionView.allowsEmptySelection = true
        collectionView.backgroundColors = [.clear]
        collectionView.dataSource = self
        collectionView.delegate = self
        collectionView.register(BrowserGridItem.self, forItemWithIdentifier: BrowserGridItem.identifier)
        collectionView.register(
            BrowserSectionHeaderView.self,
            forSupplementaryViewOfKind: NSCollectionView.elementKindSectionHeader,
            withIdentifier: BrowserSectionHeaderView.identifier
        )
        collectionView.menu = makeContextMenu()
    }

    func numberOfSections(in collectionView: NSCollectionView) -> Int {
        isSectioned ? sections.count : 1
    }

    func collectionView(_ collectionView: NSCollectionView, numberOfItemsInSection section: Int) -> Int {
        isSectioned ? sections[section].range.count : files.count
    }

    func collectionView(
        _ collectionView: NSCollectionView,
        itemForRepresentedObjectAt indexPath: IndexPath
    ) -> NSCollectionViewItem {
        let item = collectionView.makeItem(withIdentifier: BrowserGridItem.identifier, for: indexPath)
        if let gridItem = item as? BrowserGridItem, let index = fileIndex(for: indexPath) {
            gridItem.configure(with: files[index])
        }
        return item
    }

    func collectionView(
        _ collectionView: NSCollectionView,
        viewForSupplementaryElementOfKind kind: NSCollectionView.SupplementaryElementKind,
        at indexPath: IndexPath
    ) -> NSView {
        let view = collectionView.makeSupplementaryView(
            ofKind: kind,
            withIdentifier: BrowserSectionHeaderView.identifier,
            for: indexPath
        )
        if let header = view as? BrowserSectionHeaderView, indexPath.section < sections.count {
            header.configure(title: sections[indexPath.section].title)
        }
        return view
    }

    func collectionView(
        _ collectionView: NSCollectionView,
        layout collectionViewLayout: NSCollectionViewLayout,
        referenceSizeForHeaderInSection section: Int
    ) -> NSSize {
        isSectioned ? NSSize(width: collectionView.bounds.width, height: 32) : .zero
    }

    func collectionView(_ collectionView: NSCollectionView, didSelectItemsAt indexPaths: Set<IndexPath>) {
        gridSelectionDidChange()
    }

    func collectionView(_ collectionView: NSCollectionView, didDeselectItemsAt indexPaths: Set<IndexPath>) {
        gridSelectionDidChange()
    }

    private func gridSelectionDidChange() {
        updateSelection(IndexSet(collectionView.selectionIndexPaths.compactMap { fileIndex(for: $0) }))
    }
}
