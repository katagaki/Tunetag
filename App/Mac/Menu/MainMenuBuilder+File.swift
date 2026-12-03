//
//  MainMenuBuilder+File.swift
//  Tunetag
//

import AppKit

extension MainMenuBuilder {

    static func fileMenu() -> NSMenu {
        let menu = NSMenu(title: MacText.string("Menu.File"))
        menu.addItem(item("Menu.Open", action: #selector(AppDelegate.openDocument(_:)), keyEquivalent: "o"))
        menu.addItem(.separator())
        menu.addItem(item("Menu.Close", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w"))
        menu.addItem(item(
            "Menu.Save",
            action: #selector(EditorWindowController.saveDocument(_:)),
            keyEquivalent: "s"
        ))
        menu.addItem(.separator())
        let lookupItem = NSMenuItem(
            title: MacText.shared("OnlineLookup.Title"),
            action: #selector(EditorWindowController.lookUpTagsOnline(_:)),
            keyEquivalent: "l"
        )
        lookupItem.keyEquivalentModifierMask = [.command, .shift]
        menu.addItem(lookupItem)
        return menu
    }
}
