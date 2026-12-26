//
//  SceneDelegate.swift
//  Tunetag
//

import Prelude
import StoreKit
import SwiftUI
import TipKit
import UIKit
import UniformTypeIdentifiers

class SceneDelegate: UIResponder, UIWindowSceneDelegate {

    var window: UIWindow?

    // MARK: - Scene lifecycle

    func scene(_ scene: UIScene,
               willConnectTo session: UISceneSession,
               options connectionOptions: UIScene.ConnectionOptions) {
        guard let windowScene = scene as? UIWindowScene else { return }

        configureTipKit()
        promptReviewIfNeeded(in: windowScene)

        let browser = UIDocumentBrowserViewController(forOpening: [.audio])
        browser.allowsDocumentCreation = false
        browser.allowsPickingMultipleItems = true
        browser.shouldShowFileExtensions = true
        browser.delegate = self

        // The bar shows the icon, and the overflow menu shows the icon with the title
        let attributionsTitle = String(localized: "More.Attributions")
        let attributionsImage = UIImage(systemName: "info.circle")
        let showAttributions: UIActionHandler = { [weak self] _ in self?.presentAttributions() }
        let attributionsButton = UIBarButtonItem(image: attributionsImage,
                                                 primaryAction: UIAction(handler: showAttributions))
        attributionsButton.accessibilityLabel = attributionsTitle
        attributionsButton.menuRepresentation = UIAction(title: attributionsTitle, image: attributionsImage,
                                                         handler: showAttributions)
        browser.additionalLeadingNavigationBarButtonItems = [attributionsButton]

        window = UIWindow(windowScene: windowScene)
        window?.rootViewController = browser
        window?.makeKeyAndVisible()

        openFiles(at: connectionOptions.urlContexts.map(\.url))
    }

    func scene(_ scene: UIScene, openURLContexts urlContexts: Set<UIOpenURLContext>) {
        openFiles(at: urlContexts.map(\.url))
    }

    // MARK: - Private helpers

    private func configureTipKit() {
        if #available(iOS 17.0, *) {
            try? Tips.configure([
                .displayFrequency(.immediate),
                .datastoreLocation(.applicationDefault)
            ])
        }
    }

    private func promptReviewIfNeeded(in windowScene: UIWindowScene) {
        let launchCount = UserDefaults.standard.integer(forKey: "LaunchCount") + 1
        UserDefaults.standard.set(launchCount, forKey: "LaunchCount")
        guard launchCount > 2,
              !UserDefaults.standard.bool(forKey: "ReviewPrompted") else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2) {
            SKStoreReviewController.requestReview(in: windowScene)
        }
        UserDefaults.standard.set(true, forKey: "ReviewPrompted")
    }

    private func presentAttributions() {
        guard let browser = window?.rootViewController else { return }
        let hostingController = UIHostingController(rootView: AttributionsView())
        browser.present(hostingController, animated: true)
    /// Opens files sent from another app, on top of anything that's already open so its edits are kept.
    private func openFiles(at urls: [URL]) {
        guard !urls.isEmpty, var presenter = window?.rootViewController else { return }
        while let presented = presenter.presentedViewController, !presented.isBeingDismissed {
            presenter = presented
        }
        presentTagEditor(for: urls, from: presenter)
    }

    private func presentTagEditor(for urls: [URL], from presenter: UIViewController) {
        var accessedURLs: [URL] = []
        var files: [FSFile] = []

        for url in urls {
            _ = url.startAccessingSecurityScopedResource()
            accessedURLs.append(url)
            if TagLibFile.supportedExtensions().contains(url.pathExtension.lowercased()) {
                files.append(FSFile(name: url.lastPathComponent, path: url.path(percentEncoded: false)))
            }
        }

        presentTagEditor(files: files, accessedURLs: accessedURLs, from: presenter)
    }

    }

    private func presentTagEditor(files: [FSFile], accessedURLs: [URL],
                                   from presenter: UIViewController) {
        guard !files.isEmpty else {
            accessedURLs.forEach { $0.stopAccessingSecurityScopedResource() }
            let alert = UIAlertController(
                title: String(localized: "Alert.NoAudioFiles.Title"),
                message: String(localized: "Alert.NoAudioFiles.Message"),
                preferredStyle: .alert
            )
            alert.addAction(UIAlertAction(title: String(localized: "Shared.OK"), style: .default))
            presenter.present(alert, animated: true)
            return
        }
        let hostingController = UIHostingController(
            rootView: TagEditorSheet(files: files, accessedURLs: accessedURLs)
        )
        hostingController.isModalInPresentation = true
        // Wide windows, such as on iPad, get the full-screen desktop layout
        if presenter.traitCollection.horizontalSizeClass == .regular {
            hostingController.modalPresentationStyle = .fullScreen
        } else {
            hostingController.modalPresentationStyle = .pageSheet
        }
        presenter.present(hostingController, animated: true)
    }
}

// MARK: - UIDocumentBrowserViewControllerDelegate

extension SceneDelegate: UIDocumentBrowserViewControllerDelegate {

    func documentBrowser(_ controller: UIDocumentBrowserViewController,
                         didPickDocumentsAt documentURLs: [URL]) {
        presentTagEditor(for: documentURLs, from: controller)
    }
}
