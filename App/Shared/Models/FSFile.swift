//
//  FSFile.swift
//  Tunetag
//
//  Created by シン・ジャスティン on 2023/09/07.
//

import Foundation

struct FSFile: Hashable, Identifiable {

    var name: String
    var path: String

    var id: String {
        return path
    }

    func hash(into hasher: inout Hasher) {
        hasher.combine(path)
    }
}
