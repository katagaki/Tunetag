//
//  AttributionsView.swift
//  Tunetag
//

import SwiftUI

struct AttributionsView: View {

    @Environment(\.dismiss) var dismiss
    private let dependencies: [Dependency] = Dependency.loadAll()

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Link(destination: URL(string: "https://github.com/katagaki/Tunetag")!) {
                        HStack {
                            Text(verbatim: "katagaki/Tunetag")
                            Spacer()
                            Image(systemName: "arrow.up.right")
                                .foregroundStyle(.secondary)
                        }
                    }
                    .tint(.primary)
                } header: {
                    ListSectionHeader(text: "More.GitHub")
                }
                Section {
                    ForEach(DataSource.all) { source in
                        Link(destination: source.url) {
                            HStack {
                                Text(verbatim: source.name)
                                Spacer()
                                Image(systemName: "arrow.up.right")
                                    .foregroundStyle(.secondary)
                            }
                        }
                        .tint(.primary)
                    }
                } header: {
                    ListSectionHeader(text: "Attributions.DataSources")
                } footer: {
                    Text("Attributions.DataSources.Footer")
                }
                ForEach(dependencies) { dependency in
                    Section {
                        DisclosureGroup("Attributions.License") {
                            Text(dependency.licenseText)
                                .font(.caption)
                                .monospaced()
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }
                    } header: {
                        ListSectionHeader(text: dependency.displayName)
                    }
                }
            }
            .navigationTitle("More.Attributions")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(role: .close) {
                        dismiss()
                    }
                }
            }
        }
    }
}

/// Online services that tags looked up online may come from.
private struct DataSource: Identifiable {
    var id: String { name }
    let name: String
    let url: URL

    static let all: [DataSource] = [
        DataSource(name: "Shazam", url: URL(string: "https://www.shazam.com")!),
        DataSource(name: "iTunes", url: URL(string: "https://www.apple.com/itunes/")!),
        DataSource(name: "MusicBrainz", url: URL(string: "https://musicbrainz.org")!),
        DataSource(name: "Cover Art Archive", url: URL(string: "https://coverartarchive.org")!)
    ]
}
