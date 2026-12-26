//
//  ExtendedTagField.swift
//  Tunetag
//

import Foundation
import Prelude

/// One value of a raw tag property. Properties with several values have a field for each.
struct ExtendedTagField: Identifiable, Equatable {
    let id = UUID()
    var key: String
    var value: String

    static func fields(from properties: [String: [String]],
                       excluding excludedKeys: Set<String> = []) -> [ExtendedTagField] {
        let sortedKeys = properties.keys.filter { !excludedKeys.contains($0) }.sorted {
            TagKey.displayName(for: $0).localizedStandardCompare(TagKey.displayName(for: $1)) == .orderedAscending
        }
        return sortedKeys.flatMap { key in
            (properties[key] ?? []).map { ExtendedTagField(key: key, value: $0) }
        }
    }

    /// Every property's new values, where an empty array removes a property that was deleted.
    static func propertyChanges(from loadedFields: [ExtendedTagField],
                                to fields: [ExtendedTagField]) -> [String: [String]] {
        var changes: [String: [String]] = [:]
        for field in loadedFields {
            changes[field.key] = []
        }
        for field in fields where !field.value.isEmpty {
            changes[field.key, default: []].append(field.value)
        }
        return changes
    }
}
