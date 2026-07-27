import Testing
import Foundation
@testable import InputLeapProtocol

struct WireOracleTests {
    private func parseHex(_ hexString: String) -> Data {
        let hexBytes = hexString.split(separator: " ").compactMap { UInt8($0, radix: 16) }
        return Data(hexBytes)
    }

    private func formatHex(_ data: Data) -> String {
        return data.map { String(format: "%02x", $0) }.joined(separator: " ")
    }

    @Test func testControlWireFixtures() throws {
        let packageDirectory = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
        let fixtureURL = packageDirectory
            .deletingLastPathComponent()
            .appendingPathComponent("fixtures/control-wire.txt")
        let content = try String(contentsOf: fixtureURL, encoding: .utf8)
        let lines = content.components(separatedBy: .newlines).filter { !$0.isEmpty }

        #expect(lines.count == 31, "Expected 31 control wire fixtures")

        let filter = PacketStreamFilter()

        for line in lines {
            let parts = line.split(separator: "=", maxSplits: 1)
            #expect(parts.count == 2, "Line must be key=value format")

            let name = String(parts[0])
            let hexStr = String(parts[1])
            let expectedData = parseHex(hexStr)

            filter.append(expectedData)
            guard let payload = try filter.popNextPacket() else {
                Issue.record("Failed to pop packet for fixture \(name)")
                continue
            }

            do {
                let message = try Message.decode(payload: payload)
                let reEncodedFramed = message.encodeFramed()
                let actualHex = formatHex(reEncodedFramed)
                #expect(actualHex == hexStr, "Mismatch in fixture \(name): expected '\(hexStr)', got '\(actualHex)'")
            } catch {
                Issue.record("Error on fixture '\(name)': \(error)")
            }
        }
    }
}
