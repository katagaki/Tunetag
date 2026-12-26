//
//  Bridge.swift
//  PreludeBridge
//

import Foundation
import Prelude
import PreludeLookup

/// Answers JSON requests, each naming a command in "cmd".
enum Bridge {

    struct Failure: Error {
        var message: String
    }

    static func handle(_ request: Data, payload: Data?) -> (Data, Data?) {
        var output: Data?
        var response: [String: Any]
        do {
            guard let json = try JSONSerialization.jsonObject(with: request) as? [String: Any],
                  let command = json["cmd"] as? String else {
                throw Failure(message: "The request isn't a command.")
            }
            let result = try run(command, json, payload: payload, output: &output)
            response = ["ok": true, "result": result]
        } catch let failure as Failure {
            response = ["ok": false, "error": failure.message]
        } catch {
            response = ["ok": false, "error": String(describing: error)]
        }
        let data = (try? JSONSerialization.data(withJSONObject: response)) ?? Data(#"{"ok":false}"#.utf8)
        return (data, output)
    }

    private static func run(_ command: String, _ request: [String: Any], payload: Data?,
                            output: inout Data?) throws -> [String: Any] {
        switch command {
        case "info": return info()
        case "summaries": return summaries(request)
        case "read": return read(request, output: &output)
        case "cover": return cover(request, output: &output)
        case "save": return try save(request, albumArt: payload)
        case "removeAllTags": return try removeAllTags(request)
        case "tagKey": return tagKey(request)
        case "lookupSearch": return try lookupSearch(request)
        case "lookupDetail": return try lookupDetail(request)
        case "lookupApply": return try lookupApply(request)
        default: throw Failure(message: "Unknown command \(command).")
        }
    }

    // MARK: - Tags

    /// The tag's text fields by the names requests and responses use.
    private static let textFields: [(String, WritableKeyPath<Tag, String?>)] = [
        ("title", \.title), ("artist", \.artist), ("album", \.album), ("albumArtist", \.albumArtist),
        ("year", \.year), ("track", \.track), ("trackTotal", \.trackTotal), ("genre", \.genre),
        ("composer", \.composer), ("discNumber", \.discNumber), ("discTotal", \.discTotal),
        ("grouping", \.grouping), ("bpm", \.bpm), ("comment", \.comment), ("lyrics", \.lyrics),
        ("titleSortOrder", \.titleSortOrder), ("artistSortOrder", \.artistSortOrder),
        ("albumSortOrder", \.albumSortOrder), ("albumArtistSortOrder", \.albumArtistSortOrder),
        ("composerSortOrder", \.composerSortOrder), ("conductor", \.conductor), ("publisher", \.publisher),
        ("copyright", \.copyright), ("encodedBy", \.encodedBy)
    ]

    private static let readOnlyFields: [(String, KeyPath<Tag, String?>)] = [
        ("isrc", \.isrc), ("musicBrainzReleaseID", \.musicBrainzReleaseID),
        ("musicBrainzRecordingID", \.musicBrainzRecordingID), ("replayGainTrackGain", \.replayGainTrackGain),
        ("replayGainTrackPeak", \.replayGainTrackPeak), ("replayGainAlbumGain", \.replayGainAlbumGain),
        ("replayGainAlbumPeak", \.replayGainAlbumPeak)
    ]

    private static func info() -> [String: Any] {
        var canRecognize = false
        #if canImport(ShazamKit)
        canRecognize = true
        #endif
        return [
            "extensions": TagLibFile.supportedExtensions(),
            "canRecognize": canRecognize,
            "lookupFields": LookupField.allCases.map(\.rawValue),
            "defaultLookupFields": LookupField.defaultFields.map(\.rawValue).sorted()
        ]
    }

    /// The values the file list shows for each file, or null for a file that can't be read.
    private static func summaries(_ request: [String: Any]) -> [String: Any] {
        let paths = request["paths"] as? [String] ?? []
        let items: [Any] = paths.map { path in
            guard let file = TagLibFile(path: path) else { return NSNull() }
            let snapshot = TagSnapshot(file)
            var item: [String: Any] = [:]
            item["title"] = snapshot.title
            item["artist"] = snapshot.artist
            item["album"] = snapshot.album
            item["albumArtist"] = snapshot.albumArtist
            item["year"] = snapshot.year
            item["trackNumber"] = snapshot.track.map(String.init)
            item["discNumber"] = snapshot.discNumber.map(String.init)
            item["genre"] = snapshot.genre
            item["composer"] = snapshot.composer
            return item
        }
        return ["items": items]
    }

    /// The values the files share, with the album art as the payload.
    /// A single file also lists the properties the standard fields don't cover.
    private static func read(_ request: [String: Any], output: inout Data?) -> [String: Any] {
        let paths = request["paths"] as? [String] ?? []
        var snapshot: TagSnapshot?
        var properties: [String: [String]] = [:]
        if paths.count == 1 {
            if let file = TagLibFile(path: paths[0]) {
                snapshot = TagSnapshot(file)
                properties = file.properties
            }
        } else {
            snapshot = TagSnapshot.read(paths: paths)
        }
        guard let snapshot else { return ["found": false] }

        let tag = Tag(from: snapshot)
        var values: [String: Any] = [:]
        for (name, keyPath) in textFields {
            values[name] = tag[keyPath: keyPath] ?? NSNull()
        }
        for (name, keyPath) in readOnlyFields {
            values[name] = tag[keyPath: keyPath] ?? NSNull()
        }
        values["isCompilation"] = tag.isCompilation ?? NSNull()
        output = tag.albumArt

        let extendedKeys = properties.keys.filter { !TagKey.editorKeys.contains($0) }.sorted {
            TagKey.displayName(for: $0).localizedStandardCompare(TagKey.displayName(for: $1)) == .orderedAscending
        }
        let extended: [[String: Any]] = extendedKeys.flatMap { key in
            (properties[key] ?? []).map { ["key": key, "name": TagKey.displayName(for: key), "value": $0] }
        }
        return ["found": true, "tag": values, "hasAlbumArt": tag.albumArt != nil, "extended": extended]
    }

    /// A file's front cover, as the payload.
    private static func cover(_ request: [String: Any], output: inout Data?) -> [String: Any] {
        output = (request["path"] as? String).flatMap { TagLibFile(path: $0) }?.frontCover
        return ["found": output != nil]
    }

    /// Writes edited values to one file. A null or missing field is kept, and an empty one is removed.
    private static func save(_ request: [String: Any], albumArt: Data?) throws -> [String: Any] {
        guard let path = request["path"] as? String else { throw Failure(message: "No file to save.") }
        let values = request["tag"] as? [String: Any] ?? [:]
        var tag = Tag()
        for (name, keyPath) in textFields {
            tag[keyPath: keyPath] = values[name] as? String
        }
        tag.isCompilation = values["isCompilation"] as? Bool
        let properties = request["properties"] as? [String: [String]] ?? [:]
        let fileName = (path as NSString).lastPathComponent

        guard let file = TagLibFile(path: path) else { return ["saved": false, "unsupported": [String]()] }
        TagWriter.apply(tag, to: file, albumArt: albumArt,
                        albumArtRemoved: request["albumArtRemoved"] as? Bool ?? false) {
            TagTokens.replace($0, fileName: fileName)
        }
        for (key, values) in properties {
            file.setValues(values.isEmpty ? nil : values, forProperty: key)
        }
        let saved = file.save()
        return ["saved": saved, "unsupported": file.unsupportedProperties]
    }

    private static func removeAllTags(_ request: [String: Any]) throws -> [String: Any] {
        guard let path = request["path"] as? String else { throw Failure(message: "No file to change.") }
        return ["removed": TagLibFile(path: path)?.removeAllTags() ?? false]
    }

    /// The property key for a name typed by the user, and whether the standard fields already cover it.
    private static func tagKey(_ request: [String: Any]) -> [String: Any] {
        let key = TagKey.key(forDisplayName: request["name"] as? String ?? "")
        return ["key": key, "name": TagKey.displayName(for: key), "isEditorKey": TagKey.editorKeys.contains(key)]
    }

    // MARK: - Online lookup

    private static let detailLock = NSLock()
    nonisolated(unsafe) private static var details: [String: OnlineReleaseDetail] = [:]

    private static func lookupSearch(_ request: [String: Any]) throws -> [String: Any] {
        let artist = request["artist"] as? String ?? ""
        let album = request["album"] as? String ?? ""
        let release = try wait { try await AutomaticLookup.lookUp(artist: artist, album: album) }
        return ["release": release.map(json(for:)) ?? NSNull()]
    }

    /// Loads a release's tracks and pairs the files with them.
    private static func lookupDetail(_ request: [String: Any]) throws -> [String: Any] {
        guard let release = (request["release"] as? [String: Any]).flatMap(release(from:)) else {
            throw Failure(message: "No release to load.")
        }
        let paths = request["paths"] as? [String] ?? []
        let (detail, matches) = try wait {
            async let fileMatches = LookupMatch.read(paths: paths)
            do {
                let detail = try await release.source.detail(for: release)
                return (detail, LookupMatch.matched(await fileMatches, to: detail.tracks))
            } catch {
                _ = await fileMatches
                throw error
            }
        }
        detailLock.lock()
        details[cacheKey(release)] = detail
        detailLock.unlock()

        var result: [String: Any] = [
            "release": json(for: detail.release),
            "tracks": detail.tracks.map { track -> [String: Any] in
                ["id": track.id, "title": track.title, "artist": track.artist, "number": track.number,
                 "disc": track.disc]
            },
            "matches": matches.map { match -> [String: Any] in
                ["path": match.path, "filename": match.filename, "trackID": match.trackID ?? NSNull()]
            },
            "fields": LookupField.allCases.filter { $0.isAvailable(in: detail) }.map(\.rawValue)
        ]
        result["genre"] = detail.genre
        return result
    }

    /// Writes the chosen fields of each file's track.
    private static func lookupApply(_ request: [String: Any]) throws -> [String: Any] {
        guard let release = (request["release"] as? [String: Any]).flatMap(release(from:)) else {
            throw Failure(message: "No release to apply.")
        }
        detailLock.lock()
        let cached = details[cacheKey(release)]
        detailLock.unlock()
        guard let detail = cached else { throw Failure(message: "The release hasn't been loaded.") }

        let fields = Set((request["fields"] as? [String] ?? []).compactMap(LookupField.init))
            .filter { $0.isAvailable(in: detail) }
        var albumArt: Data?
        if fields.contains(.albumArt), let url = detail.release.artworkURL {
            albumArt = try? wait { try await LookupSource.data(from: url) }
        }
        let tracks = Dictionary(uniqueKeysWithValues: detail.tracks.map { ($0.id, $0) })
        var allApplied = true
        for pair in request["pairs"] as? [[String: Any]] ?? [] {
            guard let path = pair["path"] as? String, let trackID = pair["trackID"] as? String,
                  let track = tracks[trackID] else { continue }
            allApplied = detail.apply(track, fields: fields, albumArt: albumArt, toFileAt: path) && allApplied
        }
        return ["applied": allApplied]
    }

    private static func cacheKey(_ release: OnlineRelease) -> String {
        "\(release.source.rawValue):\(release.id)"
    }

    private static func json(for release: OnlineRelease) -> [String: Any] {
        var json: [String: Any] = [
            "id": release.id, "source": release.source.rawValue, "sourceName": release.source.name,
            "title": release.title, "artist": release.artist, "details": release.details
        ]
        json["country"] = release.country
        json["year"] = release.year
        json["trackCount"] = release.trackCount
        json["thumbnailURL"] = release.thumbnailURL?.absoluteString
        json["artworkURL"] = release.artworkURL?.absoluteString
        return json
    }

    private static func release(from json: [String: Any]) -> OnlineRelease? {
        guard let id = json["id"] as? String,
              let source = (json["source"] as? String).flatMap(LookupSource.init) else { return nil }
        return OnlineRelease(id: id,
                             source: source,
                             country: json["country"] as? String,
                             title: json["title"] as? String ?? "",
                             artist: json["artist"] as? String ?? "",
                             year: json["year"] as? String,
                             trackCount: json["trackCount"] as? Int,
                             details: json["details"] as? [String] ?? [],
                             thumbnailURL: (json["thumbnailURL"] as? String).flatMap(URL.init(string:)),
                             artworkURL: (json["artworkURL"] as? String).flatMap(URL.init(string:)))
    }

    /// Runs asynchronous work to its end on the calling thread, which the host keeps off its interface.
    private static func wait<T>(_ operation: @escaping () async throws -> T) throws -> T {
        let box = ResultBox<T>()
        let semaphore = DispatchSemaphore(value: 0)
        Task.detached {
            do {
                box.result = .success(try await operation())
            } catch {
                box.result = .failure(error)
            }
            semaphore.signal()
        }
        semaphore.wait()
        return try box.result!.get()
    }
}

private final class ResultBox<T>: @unchecked Sendable {
    var result: Result<T, Error>?
}
