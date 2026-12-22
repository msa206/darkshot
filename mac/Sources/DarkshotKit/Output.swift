import AppKit

/// Files and the clipboard.
enum Output {
    /// Saves with the date and time as the name. Never overwrites.
    static func save(_ data: Data, to folder: URL, at date: Date, extension kind: String = "png") throws -> URL {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.dateFormat = "yyyy-MM-dd_HH-mm-ss" // no spaces, so the path pastes cleanly into Terminal
        let name = format.string(from: date)
        for i in 1... {
            let file = folder.appendingPathComponent(i == 1 ? "\(name).\(kind)" : "\(name)_\(i).\(kind)")
            do {
                try data.write(to: file, options: .withoutOverwriting)
                return file
            } catch CocoaError.fileWriteFileExists where i < 1000 {}
        }
        fatalError() // the loop only ends by returning or throwing
    }

    @MainActor
    static func copy(png: Data) {
        let item = NSPasteboardItem(), provider = TiffOnDemand(png)
        item.setData(png, forType: .png)
        item.setDataProvider(provider, forTypes: [.tiff])
        onDemand = provider
        NSPasteboard.general.clearContents()
        NSPasteboard.general.writeObjects([item])
    }

    @MainActor private static var onDemand: TiffOnDemand? // has to live as long as the clipboard might ask

    /// Some older apps only take TIFF. It's tens of megabytes, so it's only made when one of them asks.
    private final class TiffOnDemand: NSObject, NSPasteboardItemDataProvider {
        private let png: Data
        init(_ png: Data) { self.png = png }

        func pasteboard(_ pasteboard: NSPasteboard?, item: NSPasteboardItem, provideDataForType type: NSPasteboard.PasteboardType) {
            if let tiff = NSBitmapImageRep(data: png)?.tiffRepresentation { item.setData(tiff, forType: type) }
        }
    }

    @MainActor
    static func copy(text: String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    /// The file itself, which pastes into chats, emails and Finder.
    @MainActor
    static func copy(file: URL) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.writeObjects([file as NSURL])
    }

    /// The path as you'd paste it into Terminal: quoted only when it has spaces.
    static func pasteable(_ file: URL) -> String { file.path.contains(" ") ? "\"\(file.path)\"" : file.path }
}

/// Adds errors to ~/Library/Logs/Darkshot.log.
enum Log {
    static func write(_ error: Error) {
        let file = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask)[0].appendingPathComponent("Logs/Darkshot.log")
        let line = Data("\(Date().formatted(.iso8601))  \(error)\n".utf8)
        if let handle = try? FileHandle(forWritingTo: file) {
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: line)
            try? handle.close()
        } else {
            try? line.write(to: file)
        }
    }
}
