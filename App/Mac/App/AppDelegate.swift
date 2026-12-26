//
//  AppDelegate.swift
//  Tunetag
//

import AppKit
import TipKit

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {

    private var windowControllers: [EditorWindowController] = []
    private var settingsWindowController: SettingsWindowController?
    private var isOpenPanelShown = false

    func applicationWillFinishLaunching(_ notification: Notification) {
        NSWindow.allowsAutomaticWindowTabbing = false
        NSApp.mainMenu = MainMenuBuilder.build()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        try? Tips.configure([
            .displayFrequency(.immediate),
            .datastoreLocation(.applicationDefault)
        ])
        guard windowControllers.isEmpty else { return }
        if Preferences.startsWithPreviousSelection, let session = EditorSession(urls: SessionStore.restore()) {
            open(session)
        } else {
            openEmptyWindow()
        }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        open(urls, replacing: emptyWindowController)
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag, windowControllers.isEmpty {
            openEmptyWindow()
        }
        return true
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard windowControllers.contains(where: \.hasPendingEdits) else { return .terminateNow }
        Task {
            var canTerminate = true
            for controller in windowControllers where canTerminate {
                canTerminate = await controller.confirmLeavingEdits()
            }
            sender.reply(toApplicationShouldTerminate: canTerminate)
        }
        return .terminateLater
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    func applicationSupportsSecureRestorableState(_ app: NSApplication) -> Bool {
        true
    }

    @objc func openDocument(_ sender: Any?) {
        showOpenPanel(replacing: emptyWindowController)
    }

    @objc func showSettings(_ sender: Any?) {
        if settingsWindowController == nil {
            settingsWindowController = SettingsWindowController()
            settingsWindowController?.window?.center()
        }
        settingsWindowController?.showWindow(nil)
    }

    private var emptyWindowController: EditorWindowController? {
        windowControllers.first { $0.session == nil }
    }

    private func showOpenPanel(replacing controller: EditorWindowController? = nil) {
        guard !isOpenPanelShown else { return }
        isOpenPanelShown = true
        OpenPanel.present { [weak self, weak controller] urls in
            self?.isOpenPanelShown = false
            self?.open(urls, replacing: controller)
        }
    }

    private func open(_ urls: [URL], replacing controller: EditorWindowController? = nil) {
        guard let session = EditorSession(urls: urls) else { return }
        SessionStore.remember(urls)
        if let controller {
            controller.replace(with: session)
        } else {
            open(session)
        }
    }

    private func openEmptyWindow() {
        let controller = EditorWindowController(session: nil)
        register(controller)
    }

    private func open(_ session: EditorSession) {
        let controller = EditorWindowController(session: session)
        register(controller)
    }

    private func register(_ controller: EditorWindowController) {
        controller.onClose = { [weak self, weak controller] in
            self?.windowControllers.removeAll { $0 === controller }
        }
        controller.onOpen = { [weak self, weak controller] urls, inThisWindow in
            self?.open(urls, replacing: inThisWindow ? controller : nil)
        }
        controller.onRequestOpen = { [weak self, weak controller] in
            self?.showOpenPanel(replacing: controller)
        }
        // Only the first window restores its saved frame, so later ones cascade from the front window.
        if let window = controller.window, let frontWindow = windowControllers.last?.window {
            window.setFrame(frontWindow.frame, display: false)
            window.setFrameTopLeftPoint(NSPoint(x: frontWindow.frame.minX + 24, y: frontWindow.frame.maxY - 24))
        }
        windowControllers.append(controller)
        controller.showWindow(nil)
        controller.window?.makeKeyAndOrderFront(nil)
    }
}
