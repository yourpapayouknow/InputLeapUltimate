import Foundation

public enum MacOSFolderArchiveError: Error, Equatable {
    case invalidSourceDirectory
    case invalidArchive
    case commandFailed(String)
}

public enum MacOSFolderArchive {
    public static func createZIP(from sourceDirectory: URL, at archiveURL: URL) async throws {
        try await validateSourceDirectory(sourceDirectory)

        try FileManager.default.createDirectory(
            at: archiveURL.deletingLastPathComponent(),
            withIntermediateDirectories: true
        )
        try? FileManager.default.removeItem(at: archiveURL)
        do {
            _ = try await run(
                "/usr/bin/zip",
                arguments: [
                    "-r", "-X", "-q",
                    archiveURL.path,
                    "./\(sourceDirectory.lastPathComponent)",
                ],
                currentDirectoryURL: sourceDirectory.deletingLastPathComponent()
            )
        } catch {
            try? FileManager.default.removeItem(at: archiveURL)
            throw error
        }
    }

    private static func validateSourceDirectory(_ sourceDirectory: URL) async throws {
        let worker = Task.detached(priority: .utility) {
            try validateSourceDirectoryBlocking(sourceDirectory)
        }
        try await withTaskCancellationHandler(operation: {
            try Task.checkCancellation()
            try await worker.value
        }, onCancel: {
            worker.cancel()
        })
    }

    private static func validateSourceDirectoryBlocking(_ sourceDirectory: URL) throws {
        let values = try sourceDirectory.resourceValues(
            forKeys: [.isDirectoryKey, .isSymbolicLinkKey]
        )
        guard values.isDirectory == true, values.isSymbolicLink != true else {
            throw MacOSFolderArchiveError.invalidSourceDirectory
        }
        let sourcePath = sourceDirectory.resolvingSymlinksInPath().standardizedFileURL.path
        if let enumerator = FileManager.default.enumerator(
            at: sourceDirectory,
            includingPropertiesForKeys: [.isSymbolicLinkKey]
        ) {
            for case let url as URL in enumerator {
                try Task.checkCancellation()
                guard try url.resourceValues(forKeys: [.isSymbolicLinkKey])
                    .isSymbolicLink == true else {
                    continue
                }
                let target = url.resolvingSymlinksInPath().standardizedFileURL
                let targetValues = try target.resourceValues(forKeys: [.isRegularFileKey])
                guard targetValues.isRegularFile == true,
                      target.path.hasPrefix(sourcePath + "/") else {
                    throw MacOSFolderArchiveError.invalidSourceDirectory
                }
            }
        }
    }

    public static func extractZIP(
        at archiveURL: URL,
        into destinationDirectory: URL,
        expectedDirectoryName: String
    ) async throws -> URL {
        let listing = try await run("/usr/bin/zipinfo", arguments: ["-1", archiveURL.path])
        try validateZIPEntries(listing, expectedDirectoryName: expectedDirectoryName)
        let attributes = try await run("/usr/bin/zipinfo", arguments: ["-s", archiveURL.path])
        try validateZIPEntryAttributes(attributes)

        let destinationAlreadyExisted =
            FileManager.default.fileExists(atPath: destinationDirectory.path)
        try FileManager.default.createDirectory(
            at: destinationDirectory,
            withIntermediateDirectories: true
        )
        do {
            _ = try await run(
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
        } catch {
            if !destinationAlreadyExisted {
                await Task.detached(priority: .utility) {
                    try? FileManager.default.removeItem(at: destinationDirectory)
                }.value
            }
            throw error
        }
    }

    static func validateZIPEntries(
        _ listing: String,
        expectedDirectoryName _: String
    ) throws {
        let entries = listing.split(separator: "\n", omittingEmptySubsequences: true)
        guard !entries.isEmpty else { throw MacOSFolderArchiveError.invalidArchive }
        let root = entries[0]
            .replacingOccurrences(of: "\\", with: "/")
            .split(separator: "/", omittingEmptySubsequences: true)
            .first

        for entry in entries {
            let path = entry.replacingOccurrences(of: "\\", with: "/")
            let components = path.split(separator: "/", omittingEmptySubsequences: true)
            guard !path.hasPrefix("/"),
                  !components.isEmpty,
                  components.first == root,
                  components.allSatisfy({ $0 != "." && $0 != ".." && !$0.contains(":") })
            else {
                throw MacOSFolderArchiveError.invalidArchive
            }
        }
    }

    static func validateZIPEntryAttributes(_ listing: String) throws {
        let entryTypes = Set("-dlbcps?")
        let entries = listing
            .split(separator: "\n", omittingEmptySubsequences: true)
            .compactMap { line -> Character? in
                guard let attributes = line.split(
                    maxSplits: 1,
                    omittingEmptySubsequences: true,
                    whereSeparator: \.isWhitespace
                ).first,
                attributes.count >= 7,
                let type = attributes.first,
                entryTypes.contains(type) else {
                    return nil
                }
                return type
            }
        guard !entries.isEmpty,
              entries.allSatisfy({ $0 == "-" || $0 == "d" }) else {
            throw MacOSFolderArchiveError.invalidArchive
        }
    }

    static func run(
        _ executable: String,
        arguments: [String],
        currentDirectoryURL: URL? = nil
    ) async throws -> String {
        let process = Process()
        let output = Pipe()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        process.currentDirectoryURL = currentDirectoryURL
        process.standardOutput = output
        process.standardError = output
        let terminated = AsyncStream<Void> { continuation in
            process.terminationHandler = { _ in
                continuation.yield()
                continuation.finish()
            }
        }
        try Task.checkCancellation()
        try process.run()
        let worker = Task.detached(priority: .utility) {
            output.fileHandleForReading.readDataToEndOfFile()
        }
        let data = try await withTaskCancellationHandler(operation: {
            for await _ in terminated { break }
            let data = await worker.value
            try Task.checkCancellation()
            return data
        }, onCancel: {
            if process.isRunning {
                process.terminate()
            }
            worker.cancel()
        })

        guard process.terminationStatus == 0 else {
            throw MacOSFolderArchiveError.commandFailed(
                String(decoding: data, as: UTF8.self)
            )
        }
        return String(decoding: data, as: UTF8.self)
    }
}
