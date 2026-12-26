//
//  TagFileIO.swift
//  Tunetag
//

import Foundation
import Prelude
#if canImport(UIKit)
import UIKit
#else
import AppKit
#endif

/// Writes tags to files, shared by the iOS editor and the Mac inspector.
enum TagFileIO {

    private static let maxConcurrentSaves = 4

    /// Saves several files at once, and returns whether they were all saved.
    nonisolated static func saveAll(_ tag: Tag, to files: [FSFile], albumArtRemoved: Bool,
                                    properties: [String: [String]] = [:],
                                    onProgress: @MainActor @Sendable (_ saved: Bool) -> Void) async -> Bool {
        await withTaskGroup(of: Bool.self) { group in
            var iterator = files.makeIterator()
            var allSaved = true
            func addNext() -> Bool {
                guard let file = iterator.next() else { return false }
                group.addTask {
                    await save(tag, to: file, albumArtRemoved: albumArtRemoved, properties: properties)
                }
                return true
            }
            var startedSaves = 0
            while startedSaves < maxConcurrentSaves && addNext() {
                startedSaves += 1
            }
            while let saved = await group.next() {
                allSaved = allSaved && saved
                await onProgress(saved)
                _ = addNext()
            }
            return allSaved
        }
    }

    /// - Parameter properties: Raw property values to write after the tag, where an empty array removes the property.
    nonisolated static func save(_ tag: Tag, to file: FSFile, albumArtRemoved: Bool,
                                 properties: [String: [String]] = [:]) async -> Bool {
        return await Task.detached(priority: .userInitiated) {
            // Each save opens its own file, since TagLib files can't be shared across tasks
            guard let tagFile = TagLibFile(path: file.path) else {
                debugPrint("Could not open file \(file.name) for saving")
                return false
            }
            let albumArt = tag.albumArt.flatMap { sanitizedImageData($0) }
            TagWriter.apply(tag, to: tagFile, albumArt: albumArt, albumArtRemoved: albumArtRemoved) {
                replaceTokens($0, file: file)
            }
            for (key, values) in properties {
                tagFile.setValues(values.isEmpty ? nil : values, forProperty: key)
            }
            return tagFile.save()
        }.value
    }

    nonisolated static func removeAllTags(from file: FSFile) async -> Bool {
        return await Task.detached(priority: .userInitiated) {
            guard let tagFile = TagLibFile(path: file.path) else { return false }
            return tagFile.removeAllTags()
        }.value
    }

    nonisolated static func replaceTokens(_ original: String, file: FSFile) -> String {
        TagTokens.replace(original, fileName: file.name)
    }

    nonisolated private static func sanitizedImageData(_ data: Data) -> Data? {
        #if canImport(UIKit)
        guard let image = UIImage(data: data) else { return nil }
        if let pngData = image.pngData() {
            return pngData
        }
        return image.jpegData(compressionQuality: 1.0)
        #else
        guard let bitmap = NSImage(data: data)?.tiffRepresentation.flatMap(NSBitmapImageRep.init(data:)) else {
            return nil
        }
        return bitmap.representation(using: .png, properties: [:])
            ?? bitmap.representation(using: .jpeg, properties: [.compressionFactor: 1.0])
        #endif
    }
}
