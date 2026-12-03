//
//  OnlineLookupSheet.swift
//  Tunetag
//

import PreludeLookup
import SwiftUI

/// Finds the album that the selected files belong to by recognizing their audio,
/// or by looking it up by name if their songs aren't recognized.
struct OnlineLookupSheet: View {

    @Environment(\.dismiss) private var dismiss

    var files: [FSFile]
    var onApply: () -> Void

    @State private var artist: String
    @State private var album: String
    @State private var path: [OnlineRelease] = []
    @State private var results: [OnlineRelease] = []
    @State private var identifiers: [String: Set<String>] = [:]
    @State private var isIdentifying = true
    @State private var isSearching = false
    @State private var showsSearchError = false
    @State private var showsNoMatch = false
    @FocusState private var isAlbumFocused: Bool

    init(files: [FSFile], artist: String, album: String, onApply: @escaping () -> Void) {
        self.files = files
        self.onApply = onApply
        _artist = State(initialValue: artist)
        _album = State(initialValue: album)
    }

    var body: some View {
        NavigationStack(path: $path) {
            Group {
                if isIdentifying || isSearching {
                    VStack(spacing: 12) {
                        ProgressView()
                        if isIdentifying {
                            Text(MacText.shared("OnlineLookup.Identifying"))
                                .foregroundStyle(.secondary)
                        }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    Form {
                        if results.isEmpty {
                            Section {
                                ContentUnavailableView(
                                    MacText.shared("OnlineLookup.NotRecognized"),
                                    systemImage: "music.note",
                                    description: Text(MacText.shared("OnlineLookup.NotRecognized.Description"))
                                )
                                .frame(maxWidth: .infinity)
                                .padding(.vertical, 8)
                            }
                        } else {
                            Section(MacText.shared("OnlineLookup.Results")) {
                                ForEach(results) { release in
                                    NavigationLink(value: release) {
                                        OnlineReleaseRow(release: release)
                                    }
                                }
                            }
                        }
                        searchSection
                    }
                    .formStyle(.grouped)
                }
            }
            .navigationTitle(MacText.shared("OnlineLookup.Title"))
            .navigationDestination(for: OnlineRelease.self) { release in
                OnlineReleaseView(
                    release: release,
                    files: files,
                    identifiers: identifiers,
                    onCancel: { dismiss() },
                    onApply: {
                        onApply()
                        dismiss()
                    }
                )
            }
            .safeAreaInset(edge: .bottom, spacing: 0) {
                HStack {
                    Button(MacText.shared("Shared.Cancel")) {
                        dismiss()
                    }
                    .keyboardShortcut(.cancelAction)
                    Spacer()
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .background(.bar)
            }
            .alert(MacText.shared("OnlineLookup.SearchFailed"), isPresented: $showsSearchError) {
                Button(MacText.shared("Shared.OK"), role: .cancel) { }
            }
            .alert(MacText.shared("OnlineLookup.NoMatch"), isPresented: $showsNoMatch) {
                Button(MacText.shared("Shared.OK"), role: .cancel) { }
            }
            .task {
                await identify()
            }
        }
        .frame(minWidth: 500, idealWidth: 540, minHeight: 460, idealHeight: 560)
    }

    private var searchSection: some View {
        Section(MacText.shared("OnlineLookup.SearchByName")) {
            TextField(MacText.shared("Tag.Artist"), text: $artist)
                .onSubmit { isAlbumFocused = true }
            TextField(MacText.shared("Tag.Album"), text: $album)
                .focused($isAlbumFocused)
                .onSubmit { Task { await search() } }
            HStack {
                Spacer()
                Button(MacText.shared("OnlineLookup.Search"), systemImage: "magnifyingglass") {
                    Task { await search() }
                }
                .disabled(!canSearch || isSearching)
            }
        }
    }

    private var canSearch: Bool {
        !trimmedArtist.isEmpty || !trimmedAlbum.isEmpty
    }

    private var trimmedArtist: String {
        artist.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var trimmedAlbum: String {
        album.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Recognizes the files and opens their album straight away if one clearly fits.
    private func identify() async {
        guard isIdentifying else { return }
        let result = await AutomaticLookup.lookUp(filesAt: files.map(\.path))
        results = result.releases
        identifiers = result.identifiers
        withAnimation {
            isIdentifying = false
        }
        if let bestMatch = result.bestMatch {
            path = [bestMatch]
        }
    }

    /// Looks up the single album that best matches the artist and album, and opens it.
    private func search() async {
        guard canSearch, !isSearching else { return }
        isAlbumFocused = false
        isSearching = true
        do {
            if let release = try await AutomaticLookup.lookUp(artist: trimmedArtist, album: trimmedAlbum) {
                path = [release]
            } else {
                showsNoMatch = true
            }
        } catch {
            showsSearchError = true
        }
        isSearching = false
    }
}

struct OnlineReleaseRow: View {

    var release: OnlineRelease

    var body: some View {
        HStack(spacing: 12) {
            OnlineArtwork(url: release.thumbnailURL)
                .frame(width: 48, height: 48)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: release.title)
                    .font(.body)
                    .lineLimit(2)
                Text(verbatim: release.artist)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                if !subtitle.isEmpty {
                    Text(verbatim: subtitle)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }
        }
        .padding(.vertical, 2)
    }

    private var subtitle: String {
        var parts: [String] = []
        if let year = release.year {
            parts.append(year)
        }
        if let trackCount = release.trackCount {
            parts.append(String(localized: "OnlineLookup.TrackCount \(trackCount)"))
        }
        parts.append(contentsOf: release.details)
        parts.append(release.source.name)
        return parts.joined(separator: " · ")
    }
}

/// Album art loaded from an online source, with the generic album art while it loads or if it's missing.
struct OnlineArtwork: View {

    var url: URL?

    var body: some View {
        AsyncImage(url: url) { phase in
            if let image = phase.image {
                image
                    .resizable()
                    .scaledToFill()
            } else {
                Image("Album.Generic")
                    .resizable()
                    .scaledToFill()
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 6))
        .overlay {
            RoundedRectangle(cornerRadius: 6)
                .stroke(.primary.opacity(0.1), lineWidth: 0.5)
        }
        .accessibilityHidden(true)
    }
}
