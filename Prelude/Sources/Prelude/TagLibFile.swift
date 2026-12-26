//
//  TagLibFile.swift
//  Prelude
//

#if !canImport(ObjectiveC)
import Foundation

/// A thin wrapper around TagLib::FileRef, for platforms without the Objective-C one.
/// Each instance owns its own file handle, so instances must not be shared across concurrent tasks.
public final class TagLibFile {

    private let file: OpaquePointer

    public init?(path: String) {
        guard let file = prelude_tag_file_open(path) else { return nil }
        self.file = file
    }

    deinit {
        prelude_tag_file_close(file)
    }

    /// Every property in the file, keyed by TagLib's standard property names (TITLE, ARTIST, ...).
    public var properties: [String: [String]] {
        var result: [String: [String]] = [:]
        for (key, value) in Self.collect({ prelude_tag_file_properties(file, $0, $1) }) {
            result[key, default: []].append(contentsOf: value.map { [$0] } ?? [])
        }
        return result
    }

    /// The front cover, or the first picture if no picture is marked as the front cover.
    public var frontCover: Data? {
        var length = 0
        guard let bytes = prelude_tag_file_front_cover(file, &length), length > 0 else { return nil }
        return Data(bytes: bytes, count: length)
    }

    public var usesSeparateTotals: Bool {
        prelude_tag_file_uses_separate_totals(file)
    }

    /// Property keys that the last save could not write to this format.
    public var unsupportedProperties: [String] {
        Self.collect { prelude_tag_file_unsupported_properties(file, $0, $1) }.map(\.0)
    }

    /// Sets the values for a property. Passing nil or an empty array removes the property.
    public func setValues(_ values: [String]?, forProperty key: String) {
        let strings = (values ?? []).map { strdup($0) }
        defer { strings.forEach { free($0) } }
        let pointers = strings.map { UnsafePointer($0) }
        pointers.withUnsafeBufferPointer { buffer in
            buffer.withMemoryRebound(to: UnsafePointer<CChar>.self) { rebound in
                prelude_tag_file_set_values(file, key.uppercased(), rebound.isEmpty ? nil : rebound.baseAddress,
                                            rebound.count)
            }
        }
    }

    /// Replaces the front cover. Passing nil removes the picture that frontCover returns. Other pictures are kept.
    public func setFrontCover(_ data: Data?) {
        guard let data, !data.isEmpty else {
            prelude_tag_file_set_front_cover(file, nil, 0)
            return
        }
        data.withUnsafeBytes { bytes in
            prelude_tag_file_set_front_cover(file, bytes.baseAddress, bytes.count)
        }
    }

    public func save() -> Bool {
        prelude_tag_file_save(file)
    }

    /// Removes every tag from the file and writes the change to disk.
    public func removeAllTags() -> Bool {
        prelude_tag_file_remove_all_tags(file)
    }

    public static func supportedExtensions() -> [String] {
        collect { prelude_tag_supported_extensions($0, $1) }.map { $0.0.lowercased() }
    }

    private final class Collector {
        var pairs: [(String, String?)] = []
    }

    private static func collect(_ body: (UnsafeMutableRawPointer, PreludeStringSink) -> Void) -> [(String, String?)] {
        let collector = Collector()
        body(Unmanaged.passUnretained(collector).toOpaque()) { context, key, value in
            guard let context else { return }
            Unmanaged<Collector>.fromOpaque(context).takeUnretainedValue().pairs
                .append((String(cString: key), value.map { String(cString: $0) }))
        }
        return collector.pairs
    }
}
#endif
