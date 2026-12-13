//
//  IncludeSubfoldersTip.swift
//  Tunetag
//

import SwiftUI
import TipKit

struct IncludeSubfoldersTip: Tip {

    @Parameter static var hasHiddenSubfolders: Bool = false

    var title: Text {
        Text("Tip.IncludeSubfolders.Title", tableName: "Mac")
    }

    var message: Text? {
        Text("Tip.IncludeSubfolders.Message", tableName: "Mac")
    }

    var image: Image? {
        Image(systemName: "folder.badge.plus")
    }

    var rules: [Rule] {
        #Rule(Self.$hasHiddenSubfolders) { $0 == true }
    }
}
