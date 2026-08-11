import Foundation
import InputLeapProtocol
import InputLeapPlatform
import InputLeapCore

func printUsage() {
    print("""
    InputLeap Swift Native CLI v1.6.0
    Usage:
      inputleap-cli --server [--port <port>]
      inputleap-cli --client <host> [--port <port>] [--name <name>]
      inputleap-cli --check-permission
    """)
}

let args = CommandLine.arguments

if args.contains("--check-permission") {
    let trusted = PlatformUtils.checkAccessibilityPermissions()
    print("Accessibility Permission Trusted: \(trusted)")
    exit(trusted ? 0 : 1)
} else if args.contains("--server") {
    var port: UInt16 = 24800
    if let pIdx = args.firstIndex(of: "--port"), pIdx + 1 < args.count, let p = UInt16(args[pIdx + 1]) {
        port = p
    }
    let server = ServerSession()
    server.onStateChanged = { state in
        print("[Server State] \(state)")
    }
    do {
        try server.start(port: port)
        print("InputLeap Server listening on port \(port). Press Ctrl+C to exit.")
        dispatchMain()
    } catch {
        print("Failed to start server: \(error)")
        exit(1)
    }
} else if args.contains("--client") {
    guard let cIdx = args.firstIndex(of: "--client"), cIdx + 1 < args.count else {
        printUsage()
        exit(1)
    }
    let host = args[cIdx + 1]
    var port: UInt16 = 24800
    if let pIdx = args.firstIndex(of: "--port"), pIdx + 1 < args.count, let p = UInt16(args[pIdx + 1]) {
        port = p
    }
    var name = "mac"
    if let nIdx = args.firstIndex(of: "--name"), nIdx + 1 < args.count {
        name = args[nIdx + 1]
    }
    let client = ClientSession(clientName: name)
    client.onStateChanged = { state in
        print("[Client State] \(state)")
    }
    client.connect(host: host, port: port)
    print("InputLeap Client connecting to \(host):\(port)... Press Ctrl+C to exit.")
    dispatchMain()
} else {
    printUsage()
}
