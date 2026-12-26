//
//  TagTokens.swift
//  Prelude
//

import Foundation

public enum TagTokens {

    /// Replaces %FILENAME%, %SPLITFRONT% and %SPLITBACK% with parts of the file's name.
    public static func replace(_ original: String, fileName: String) -> String {
        var newString = original
        let nameWithoutExtension = (fileName as NSString).deletingPathExtension
        let (front, back) = split(nameWithoutExtension)
        let tokens: [String: String] = [
            "fileName": nameWithoutExtension,
            "splitFront": front,
            "splitBack": back
        ]
        for (key, value) in tokens {
            newString = newString.replacingOccurrences(of: "%\(key)%", with: value, options: .caseInsensitive)
        }
        return newString
    }

    /// Splits at the first spaced dash, so hyphens inside names such as "Jay-Z" are kept, or else at the first dash.
    private static func split(_ name: String) -> (front: String, back: String) {
        guard let dash = name.range(of: " - ") ?? name.range(of: "-") else {
            return (name.trimmingCharacters(in: .whitespaces), "")
        }
        return (name[..<dash.lowerBound].trimmingCharacters(in: .whitespaces),
                name[dash.upperBound...].trimmingCharacters(in: .whitespaces))
    }
}
