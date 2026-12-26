//
//  TagInspectorModel.swift
//  Tunetag
//

import Foundation
import Observation
import Prelude

/// Follows the browser's selection, reading the selected files' tags once the
/// selection has settled, and writing edits back to all of them.
@MainActor @Observable
final class TagInspectorModel {

    private static let selectionDebounce: Duration = .milliseconds(250)

    private(set) var files: [FSFile] = []
    private(set) var loadedFiles: [FSFile] = []
    private(set) var loadedTag = Tag()
    private(set) var isLoading = false
    private(set) var isSaving = false
    private(set) var savedFileCount = 0
    private(set) var loadedExtendedFields: [ExtendedTagField] = []
    private(set) var unsupportedKeys: [String] = []
    var isShowingSaveError = false
    var isShowingRemoveTagsError = false
    var isShowingUnsupportedKeys = false
    var isShowingOnlineLookup = false
    var isShowingSaveBeforeOnlineLookup = false
    var tag = Tag() {
        didSet { notifyDirtyChangeIfNeeded() }
    }
    var isAlbumArtRemoved = false {
        didSet { notifyDirtyChangeIfNeeded() }
    }
    /// The file's tags that the standard fields don't cover, read only when a single file is selected.
    var extendedFields: [ExtendedTagField] = [] {
        didSet { notifyDirtyChangeIfNeeded() }
    }
    var showsExtendedTags = Preferences.showsExtendedTags {
        didSet {
            // Hidden edits would be saved without being seen, so drop them
            if !showsExtendedTags {
                extendedFields = loadedExtendedFields
            }
        }
    }

    @ObservationIgnored private var loadTask: Task<Void, Never>?
    @ObservationIgnored private var writeTask: Task<Bool, Never>?
    @ObservationIgnored private var wasDirty = false
    @ObservationIgnored var onSave: (([FSFile]) -> Void)?
    @ObservationIgnored var onDirtyChange: ((Bool) -> Void)?

    var isBatchEditing: Bool {
        loadedFiles.count > 1
    }

    var isDirty: Bool {
        !loadedFiles.isEmpty && (tag != loadedTag || isAlbumArtRemoved || extendedFields != loadedExtendedFields)
    }

    /// Whether edits would be lost by showing other files or closing the window.
    var hasPendingEdits: Bool {
        isDirty || isSaving
    }

    var canEditExtendedTags: Bool {
        showsExtendedTags && loadedFiles.count == 1
    }

    var canSave: Bool {
        isDirty && !isLoading && !isSaving && tag.hasValidNumbers && loadedFiles == files
    }

    var canLookUpOnline: Bool {
        !loadedFiles.isEmpty && !isLoading && !isSaving && loadedFiles == files
    }

    func requestOnlineLookup() {
        guard canLookUpOnline else { return }
        if isDirty {
            isShowingSaveBeforeOnlineLookup = true
        } else {
            isShowingOnlineLookup = true
        }
    }

    func reloadAfterOnlineLookup(_ writtenFiles: [FSFile]) {
        Task {
            await finishWriting(writtenFiles)
        }
    }

    func select(_ newFiles: [FSFile]) {
        guard newFiles != files else { return }
        loadTask?.cancel()
        files = newFiles
        guard !newFiles.isEmpty else {
            isLoading = false
            show(Tag(), extendedFields: [], for: [])
            return
        }
        isLoading = true
        loadTask = Task { [weak self] in
            try? await Task.sleep(for: Self.selectionDebounce)
            guard !Task.isCancelled else { return }
            await self?.load(newFiles)
        }
    }

    func save() {
        guard canSave else { return }
        let savingFiles = files
        let changes = tag.changes(from: loadedTag)
        let albumArtRemoved = isAlbumArtRemoved
        let savingProperties = extendedFields != loadedExtendedFields
            ? ExtendedTagField.propertyChanges(from: loadedExtendedFields, to: extendedFields)
            : [:]
        isSaving = true
        savedFileCount = 0
        writeTask = Task {
            let allSaved = await TagFileIO.saveAll(changes, to: savingFiles, albumArtRemoved: albumArtRemoved,
                                                   properties: savingProperties) { _ in
                self.savedFileCount += 1
            }
            guard allSaved else {
                // Keeps the edits in the form, so saving can be tried again
                onSave?(savingFiles)
                isSaving = false
                isShowingSaveError = true
                return false
            }
            await finishWriting(savingFiles)
            if loadedFiles == savingFiles {
                reportUnsupportedKeys(in: savingProperties)
            }
            return !isShowingUnsupportedKeys
        }
    }

    /// Saves the edits, and returns whether everything was saved.
    func saveAndWait() async -> Bool {
        guard canSave else { return false }
        save()
        return await waitForWriting()
    }

    /// Waits for files that are being written, and returns whether everything was written.
    func waitForWriting() async -> Bool {
        await writeTask?.value ?? true
    }

    func discardEdits() {
        tag = loadedTag
        isAlbumArtRemoved = false
        extendedFields = loadedExtendedFields
    }

    func addExtendedField(key: String, value: String) {
        extendedFields.append(ExtendedTagField(key: key, value: value))
    }

    func removeExtendedField(_ field: ExtendedTagField) {
        extendedFields.removeAll { $0.id == field.id }
    }

    /// Lists the saved properties that didn't come back when the file was read again.
    private func reportUnsupportedKeys(in properties: [String: [String]]) {
        let loadedKeys = Set(loadedExtendedFields.map(\.key))
        let missingKeys = properties.filter { !$0.value.isEmpty && !loadedKeys.contains($0.key) }.keys
        guard !missingKeys.isEmpty else { return }
        unsupportedKeys = missingKeys.map { TagKey.displayName(for: $0) }.sorted()
        isShowingUnsupportedKeys = true
    }

    func removeAllTags() {
        guard !loadedFiles.isEmpty, !isLoading, !isSaving else { return }
        let removingFiles = loadedFiles
        isSaving = true
        savedFileCount = 0
        writeTask = Task {
            var allRemoved = true
            for file in removingFiles {
                let removed = await TagFileIO.removeAllTags(from: file)
                allRemoved = allRemoved && removed
                savedFileCount += 1
            }
            await finishWriting(removingFiles)
            isShowingRemoveTagsError = !allRemoved
            return allRemoved
        }
    }

    /// Re-reads the files that were written, so tokens show as the values they became.
    private func finishWriting(_ writtenFiles: [FSFile]) async {
        onSave?(writtenFiles)
        if writtenFiles == files {
            await load(writtenFiles)
        }
        isSaving = false
    }

    private func load(_ filesToLoad: [FSFile]) async {
        let paths = filesToLoad.map(\.path)
        let (snapshot, properties) = await Task.detached(priority: .userInitiated) {
            () -> (TagSnapshot?, [String: [String]]) in
            guard paths.count == 1 else { return (TagSnapshot.read(paths: paths), [:]) }
            guard let file = TagLibFile(path: paths[0]) else { return (nil, [:]) }
            return (TagSnapshot(file), file.properties)
        }.value
        guard !Task.isCancelled, filesToLoad == files else { return }
        show(snapshot.map { Tag(from: $0) } ?? Tag(),
             extendedFields: ExtendedTagField.fields(from: properties, excluding: TagKey.editorKeys),
             for: filesToLoad)
        isLoading = false
    }

    private func show(_ newTag: Tag, extendedFields newExtendedFields: [ExtendedTagField], for newFiles: [FSFile]) {
        loadedFiles = newFiles
        loadedTag = newTag
        tag = newTag
        isAlbumArtRemoved = false
        loadedExtendedFields = newExtendedFields
        extendedFields = newExtendedFields
    }

    private func notifyDirtyChangeIfNeeded() {
        guard isDirty != wasDirty else { return }
        wasDirty = isDirty
        onDirtyChange?(isDirty)
    }
}
