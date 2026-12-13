//
//  EmptySessionViewController.swift
//  Tunetag
//

import AppKit

final class EmptySessionViewController: NSViewController {

    var onSelectFolder: (() -> Void)?
    var onDrop: (([URL]) -> Void)?

    override func loadView() {
        let dropView = EmptyDropView()
        dropView.onDrop = { [weak self] urls in
            self?.onDrop?(urls)
        }

        let iconView = NSImageView()
        iconView.image = NSImage(systemSymbolName: "folder", accessibilityDescription: nil)
        iconView.symbolConfiguration = .init(pointSize: 44, weight: .light)
        iconView.contentTintColor = .tertiaryLabelColor

        let titleLabel = NSTextField(labelWithString: MacText.string("Welcome.Title"))
        titleLabel.font = .preferredFont(forTextStyle: .title2)
        titleLabel.alignment = .center

        let messageLabel = NSTextField(wrappingLabelWithString: MacText.string("Welcome.Message"))
        messageLabel.font = .preferredFont(forTextStyle: .body)
        messageLabel.textColor = .secondaryLabelColor
        messageLabel.alignment = .center

        let selectButton = NSButton(
            title: MacText.string("Welcome.SelectFolder"),
            target: self,
            action: #selector(selectFolderClicked(_:))
        )
        selectButton.bezelStyle = .rounded
        selectButton.controlSize = .large
        selectButton.keyEquivalent = "\r"

        let stack = NSStackView(views: [iconView, titleLabel, messageLabel, selectButton])
        stack.orientation = .vertical
        stack.alignment = .centerX
        stack.spacing = 10
        stack.setCustomSpacing(16, after: iconView)
        stack.setCustomSpacing(20, after: messageLabel)
        stack.translatesAutoresizingMaskIntoConstraints = false
        dropView.addSubview(stack)

        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: dropView.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: dropView.centerYAnchor),
            messageLabel.widthAnchor.constraint(lessThanOrEqualToConstant: 360)
        ])

        view = dropView
    }

    @objc private func selectFolderClicked(_ sender: Any?) {
        onSelectFolder?()
    }
}

private final class EmptyDropView: NSView {

    var onDrop: (([URL]) -> Void)?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        registerForDraggedTypes([.fileURL])
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        droppableURLs(in: sender).isEmpty ? [] : .copy
    }

    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation {
        droppableURLs(in: sender).isEmpty ? [] : .copy
    }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        let urls = droppableURLs(in: sender)
        guard !urls.isEmpty else { return false }
        DispatchQueue.main.async { [weak self] in
            self?.onDrop?(urls)
        }
        return true
    }

    private func droppableURLs(in info: NSDraggingInfo) -> [URL] {
        let urls = info.draggingPasteboard.readObjects(
            forClasses: [NSURL.self],
            options: [.urlReadingFileURLsOnly: true]
        ) as? [URL] ?? []
        return urls.filter { url in
            url.hasDirectoryPath || AudioFileLister.supportedExtensions.contains(url.pathExtension.lowercased())
        }
    }
}
