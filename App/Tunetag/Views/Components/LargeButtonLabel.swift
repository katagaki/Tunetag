//
//  LargeButtonLabel.swift
//  Tunetag
//

import SwiftUI

struct LargeButtonLabel: View {

    var iconName: String
    var text: String

    var body: some View {
        HStack(alignment: .center, spacing: 4.0) {
            Image(systemName: iconName)
            Text(NSLocalizedString(text, comment: ""))
                .padding([.top, .bottom], 8.0)
        }
        .padding([.leading, .trailing], 10.0)
    }
}
