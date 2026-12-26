//
//  TagEditorSheet.swift
//  Tunetag
//

import SwiftUI

struct TagEditorSheet: View {

    @Environment(\.dismiss) var dismiss
    var files: [FSFile]
    var accessedURLs: [URL] = []
    @State var showsTokens: Bool = false
    @State var hasUnsavedChanges: Bool = false
    @State var showsDiscardConfirmation: Bool = false

    var body: some View {
        NavigationStack {
            TagEditorView(files: files, isEdited: $hasUnsavedChanges)
                .toolbar {
                    ToolbarItem(placement: .topBarTrailing) {
                        Button("TagEditor.Tokens.Title", systemImage: "questionmark") {
                            showsTokens = true
                        }
                        .popoverTip(AvailableTokensTip(), arrowEdge: .top)
                        .popover(isPresented: $showsTokens) {
                            AvailableTokensPopover()
                                .presentationCompactAdaptation(.popover)
                        }
                    }
                    ToolbarItem(placement: .topBarTrailing) {
                        Button(role: .close) {
                            if hasUnsavedChanges {
                                showsDiscardConfirmation = true
                            } else {
                                dismiss()
                            }
                        }
                        .confirmationDialog("TagEditor.DiscardChanges.Confirm", isPresented: $showsDiscardConfirmation,
                                            titleVisibility: .visible) {
                            Button("TagEditor.DiscardChanges", role: .destructive) {
                                dismiss()
                            }
                        }
                    }
                }
        }
        .onDisappear {
            accessedURLs.forEach { $0.stopAccessingSecurityScopedResource() }
        }
    }
}
