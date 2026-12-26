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
        let componentsDash = nameWithoutExtension
            .components(separatedBy: "-").map { string in
                string.trimmingCharacters(in: .whitespaces)
            }
        let tokens: [String: String] = [
            "fileName": nameWithoutExtension,
            "splitFront": componentsDash[0],
            "splitBack": componentsDash.count >= 2 ? componentsDash[1] : ""
        ]
        for (key, value) in tokens {
            newString = newString.replacingOccurrences(of: "%\(key)%", with: value, options: .caseInsensitive)
        }
        return newString
    }
}
