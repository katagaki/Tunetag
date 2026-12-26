//
//  TagEditorView+Saving.swift
//  Tunetag
//

import Prelude
import SwiftUI

extension TagEditorView {

    func readAllTagData() async {
        withAnimation(.snappy.speed(2)) {
            isReadingTags = true
        }
        let filesToRead = files
        let tagCombined = await Task.detached(priority: .userInitiated) {
            TagSnapshot.read(paths: filesToRead.map(\.path))
        }.value

        tagData = tagCombined.map { Tag(from: $0) } ?? Tag()
        loadedTagData = tagData
        isAlbumArtRemoved = false
        withAnimation(.snappy.speed(2)) {
            isReadingTags = false
        }
    }

    func saveAllTagData() async -> Bool {
        withAnimation(.snappy.speed(2)) {
            savedFileCount = 0
            totalFileCount = files.count
        }
        return await TagFileIO.saveAll(tagData.changes(from: loadedTagData), to: files,
                                       albumArtRemoved: isAlbumArtRemoved) { saved in
            withAnimation(.snappy.speed(2)) {
                if saved {
                    savedFileCount += 1
                }
            }
        }
    }

    func removeAllTagsFromFiles() async {
        changeSaveState(to: .saving)
        var allRemoved = true
        for file in files {
            let removed = await TagFileIO.removeAllTags(from: file)
            allRemoved = allRemoved && removed
        }
        await readAllTagData()
        changeSaveState(to: allRemoved ? .saved : .notSaved)
        showsRemoveTagsError = !allRemoved
    }
}
