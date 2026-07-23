import Foundation

public enum MacOSFolderArchiveError: Error, Equatable {
    case invalidSourceDirectory
    case invalidArchive
    case commandFailed(String)
}

public enum MacOSFolderArchive {
    public static func createZIP(from sourceDirectory: URL, at archiveURL: URL) throws {
        let values = try sourceDirectory.resourceValues(forKeys: [.isDirectoryKey])
        guard values.isDirectory == true else {
            throw MacOSFolderArchiveError.invalidSourceDirectory
        }

        try FileManager.default.createDirectory(
            at: archiveURL.deletingLastPathComponent(),
            withIntermediateDirectories: true
        )
        try? FileManager.default.removeItem(at: archiveURL)
        _ = try run(
            "/usr/bin/ditto",
            arguments: [
                "-c", "-k", "--keepParent",
                "--norsrc", "--noextattr", "--noacl",
                sourceDirectory.path,
                archiveURL.path,
            ]
        )
    }

    public static func extractZIP(
        at archiveURL: URL,
        into destinationDirectory: URL,
        expectedDirectoryName: String
    ) throws -> URL {
        let listing = try run("/usr/bin/zipinfo", arguments: ["-1", archiveURL.path])
        try validateZIPEntries(listing, expectedDirectoryName: expectedDirectoryName)

        try FileManager.default.createDirectory(
            at: destinationDirectory,
            withIntermediateDirectories: true
        )
        _ = try run(
            "/usr/bin/ditto",
            arguments: ["-x", "-k", archiveURL.path, destinationDirectory.path]
        )

        let extractedURL = destinationDirectory.appendingPathComponent(
            expectedDirectoryName,
            isDirectory: true
        )
        let values = try extractedURL.resourceValues(
            forKeys: [.isDirectoryKey, .isSymbolicLinkKey]
        )
        guard values.isDirectory == true, values.isSymbolicLink != true else {
            throw MacOSFolderArchiveError.invalidArchive
        }
        return extractedURL
    }

    static func validateZIPEntries(
        _ listing: String,
        expectedDirectoryName: String
    ) throws {
        let entries = listing.split(separator: "\n", omittingEmptySubsequences: true)
        guard !entries.isEmpty else { throw MacOSFolderArchiveError.invalidArchive }

        for entry in entries {
            let path = entry.replacingOccurrences(of: "\\", with: "/")
            let components = path.split(separator: "/", omittingEmptySubsequences: true)
            guard !path.hasPrefix("/"),
                  !components.isEmpty,
                  components.first == Substring(expectedDirectoryName),
                  components.allSatisfy({ $0 != "." && $0 != ".." && !$0.contains(":") })
            else {
                throw MacOSFolderArchiveError.invalidArchive
            }
        }
    }

    private static func run(_ executable: String, arguments: [String]) throws -> String {
        let process = Process()
        let output = Pipe()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        process.standardOutput = output
        process.standardError = output
        try process.run()
        let data = output.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()

        guard process.terminationStatus == 0 else {
            throw MacOSFolderArchiveError.commandFailed(
                String(decoding: data, as: UTF8.self)
            )
        }
        return String(decoding: data, as: UTF8.self)
    }
}
