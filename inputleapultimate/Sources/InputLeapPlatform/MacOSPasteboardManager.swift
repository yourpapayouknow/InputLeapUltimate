import Foundation
import AppKit

public final class MacOSPasteboardManager {
    private static let lazyFileMarker = NSPasteboard.PasteboardType("org.inputleap.lazy-file")

    private let pasteboard: NSPasteboard
    private var lastChangeCount: Int
    private var lazyFileProviders: [LazyFileURLProvider] = []

    public init(pasteboard: NSPasteboard = .general) {
        self.pasteboard = pasteboard
        self.lastChangeCount = pasteboard.changeCount
    }

    public func hasChanged() -> Bool {
        let current = pasteboard.changeCount
        if current != lastChangeCount {
            lastChangeCount = current
            return true
        }
        return false
    }

    public func getCurrentText() -> String? {
        return pasteboard.string(forType: .string)
    }

    public func getCurrentFileURLs() -> [URL] {
        guard pasteboard.availableType(from: [Self.lazyFileMarker]) == nil else {
            return []
        }
        let objects = pasteboard.readObjects(
            forClasses: [NSURL.self],
            options: [.urlReadingFileURLsOnly: true]
        ) as? [NSURL]
        return objects?.map { $0 as URL } ?? []
    }

    public func setText(_ text: String) {
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        lazyFileProviders.removeAll()
        lastChangeCount = pasteboard.changeCount
    }

    @discardableResult
    public func setLazyFileURLs(_ resolvers: [() -> URL?]) -> Bool {
        guard !resolvers.isEmpty else { return false }

        let providers = resolvers.map(LazyFileURLProvider.init)
        let items = providers.map { provider in
            let item = NSPasteboardItem()
            item.setString("1", forType: Self.lazyFileMarker)
            item.setDataProvider(provider, forTypes: [.fileURL])
            return item
        }

        pasteboard.clearContents()
        guard pasteboard.writeObjects(items) else { return false }
        lazyFileProviders = providers
        lastChangeCount = pasteboard.changeCount
        return true
    }

}

private final class LazyFileURLProvider: NSObject, NSPasteboardItemDataProvider {
    private let resolve: () -> URL?

    init(resolve: @escaping () -> URL?) {
        self.resolve = resolve
    }

    func pasteboard(
        _ pasteboard: NSPasteboard?,
        item: NSPasteboardItem,
        provideDataForType type: NSPasteboard.PasteboardType
    ) {
        guard type == .fileURL, let url = resolve() else { return }
        item.setString(url.absoluteString, forType: .fileURL)
    }
}
