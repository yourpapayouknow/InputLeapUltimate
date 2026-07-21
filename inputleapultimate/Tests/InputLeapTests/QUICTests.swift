import Testing
import Foundation
import CryptoKit
@testable import InputLeapCore

struct QUICTests {
    @Test func testFileMessageEncodingDecoding() throws {
        let manifest = FileManifest(fileName: "test.txt", relativePath: "test.txt", fileSize: 1024, sha256: "abcd1234ef")
        let offerMsg = QUICFileMessage.offer(manifest: [manifest])

        let encoder = JSONEncoder()
        let decoder = JSONDecoder()

        let data = try encoder.encode(offerMsg)
        let decodedMsg = try decoder.decode(QUICFileMessage.self, from: data)

        #expect(decodedMsg == offerMsg)
    }

    @Test func testSHA256Integrity() {
        let sampleData = Data("InputLeap QUIC File Transfer Payload".utf8)
        let digest = SHA256.hash(data: sampleData)
        let shaStr = digest.map { String(format: "%02x", $0) }.joined()

        #expect(shaStr.count == 64)
    }

    @Test func testFileSHA256UsesIncrementalReads() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let data = Data((0..<1024).map { UInt8($0 % 251) })
        try data.write(to: url)
        defer { try? FileManager.default.removeItem(at: url) }

        let expected = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        #expect(try sha256Hex(ofFileAt: url, chunkSize: 17) == expected)
    }

    @Test func testPathSanitization() {
        let unsafePaths = ["../etc/passwd", "../../secret.txt", "/abs/path/file.txt", "normal.png"]
        let safeResults = unsafePaths.map { ($0 as NSString).lastPathComponent }

        #expect(safeResults[0] == "passwd")
        #expect(safeResults[1] == "secret.txt")
        #expect(safeResults[2] == "file.txt")
        #expect(safeResults[3] == "normal.png")
    }
}
