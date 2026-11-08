import CryptoKit
import Darwin
import Foundation
import Network
import Security

public enum ControlTLSError: LocalizedError {
    case certificateNotFound
    case certificateImportFailed(OSStatus)
    case identityCreationFailed(OSStatus)
    case invalidFingerprint
    case noTrustedPeerCertificates

    public var errorDescription: String? {
        switch self {
        case .certificateNotFound:
            return "InputLeap TLS certificate was not found. Start the original InputLeap once to generate SSL/InputLeap.pem."
        case .certificateImportFailed(let status):
            return "Could not load the InputLeap TLS certificate (Security error \(status))."
        case .identityCreationFailed(let status):
            return "Could not create the InputLeap TLS identity (Security error \(status))."
        case .invalidFingerprint:
            return "The InputLeap trusted fingerprint file contains no valid SHA-256 fingerprint."
        case .noTrustedPeerCertificates:
            return "No trusted InputLeap peer certificate is configured. Trust the peer in the original InputLeap first."
        }
    }
}

private enum TemporaryKeychain {
    typealias Create = @convention(c) (
        UnsafePointer<CChar>?, UInt32, UnsafeRawPointer?, UInt8, SecAccess?, UnsafeMutablePointer<SecKeychain?>?
    ) -> OSStatus
    typealias CreateAccess = @convention(c) (
        CFString, CFArray?, UnsafeMutablePointer<SecAccess?>?
    ) -> OSStatus
    typealias Unlock = @convention(c) (
        SecKeychain?, UInt32, UnsafeRawPointer?, UInt8
    ) -> OSStatus
    typealias Delete = @convention(c) (SecKeychain) -> OSStatus

    // Keep the original PEM private key out of the user's default keychain.
    static let create: Create = {
        let handle = dlopen("/System/Library/Frameworks/Security.framework/Security", RTLD_LAZY)!
        return unsafeBitCast(dlsym(handle, "SecKeychainCreate"), to: Create.self)
    }()
    static let createAccess: CreateAccess = {
        let handle = dlopen("/System/Library/Frameworks/Security.framework/Security", RTLD_LAZY)!
        return unsafeBitCast(dlsym(handle, "SecAccessCreate"), to: CreateAccess.self)
    }()
    static let unlock: Unlock = {
        let handle = dlopen("/System/Library/Frameworks/Security.framework/Security", RTLD_LAZY)!
        return unsafeBitCast(dlsym(handle, "SecKeychainUnlock"), to: Unlock.self)
    }()
    static let delete: Delete = {
        let handle = dlopen("/System/Library/Frameworks/Security.framework/Security", RTLD_LAZY)!
        return unsafeBitCast(dlsym(handle, "SecKeychainDelete"), to: Delete.self)
    }()
}

public final class ControlTLSIdentity: @unchecked Sendable {
    let identity: SecIdentity
    public let certificateSHA256: Data
    private let keychain: SecKeychain
    private let keychainPassword: String

    public init(pemURL: URL) throws {
        guard let pemData = try? Data(contentsOf: pemURL) else {
            throw ControlTLSError.certificateNotFound
        }

        let keychainURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("inputleap-\(UUID().uuidString).keychain-db")
        let password = UUID().uuidString
        var temporaryKeychain: SecKeychain?
        let createStatus = password.withCString { passwordPointer in
            keychainURL.path.withCString { pathPointer in
                TemporaryKeychain.create(
                    pathPointer,
                    UInt32(password.utf8.count),
                    passwordPointer,
                    0,
                    nil,
                    &temporaryKeychain
                )
            }
        }
        guard createStatus == errSecSuccess, let temporaryKeychain else {
            throw ControlTLSError.identityCreationFailed(createStatus)
        }

        var importAccess: SecAccess?
        let accessStatus = TemporaryKeychain.createAccess(
            "InputLeap TLS identity" as CFString,
            nil,
            &importAccess
        )
        guard accessStatus == errSecSuccess, let importAccess else {
            _ = TemporaryKeychain.delete(temporaryKeychain)
            throw ControlTLSError.identityCreationFailed(accessStatus)
        }

        var importParameters = SecItemImportExportKeyParameters(
            version: UInt32(SEC_KEY_IMPORT_EXPORT_PARAMS_VERSION),
            flags: [],
            passphrase: nil,
            alertTitle: nil,
            alertPrompt: nil,
            accessRef: Unmanaged.passUnretained(importAccess),
            keyUsage: nil,
            keyAttributes: nil
        )
        var format = SecExternalFormat.formatUnknown
        var itemType = SecExternalItemType.itemTypeUnknown
        var importedItems: CFArray?
        let importStatus = SecItemImport(
            pemData as CFData,
            nil,
            &format,
            &itemType,
            [],
            &importParameters,
            temporaryKeychain,
            &importedItems
        )
        guard importStatus == errSecSuccess else {
            _ = TemporaryKeychain.delete(temporaryKeychain)
            throw ControlTLSError.certificateImportFailed(importStatus)
        }

        let items = importedItems as? [AnyObject] ?? []
        guard let certificateObject = items.first(where: {
            CFGetTypeID($0) == SecCertificateGetTypeID()
        }) else {
            _ = TemporaryKeychain.delete(temporaryKeychain)
            throw ControlTLSError.certificateImportFailed(errSecDecode)
        }
        let certificate = unsafeDowncast(certificateObject, to: SecCertificate.self)

        var importedIdentity: SecIdentity?
        let identityStatus = SecIdentityCreateWithCertificate(
            temporaryKeychain,
            certificate,
            &importedIdentity
        )
        guard identityStatus == errSecSuccess, let importedIdentity else {
            _ = TemporaryKeychain.delete(temporaryKeychain)
            throw ControlTLSError.identityCreationFailed(identityStatus)
        }

        keychain = temporaryKeychain
        keychainPassword = password
        identity = importedIdentity
        certificateSHA256 = Data(SHA256.hash(data: SecCertificateCopyData(certificate) as Data))
    }

    func unlockForTLS() throws {
        let status = keychainPassword.withCString {
            TemporaryKeychain.unlock(
                keychain,
                UInt32(keychainPassword.utf8.count),
                $0,
                1
            )
        }
        guard status == errSecSuccess else {
            throw ControlTLSError.identityCreationFailed(status)
        }
    }

    deinit {
        _ = TemporaryKeychain.delete(keychain)
    }
}

public struct ControlTLSConfiguration: @unchecked Sendable {
    let identity: ControlTLSIdentity
    let trustedPeerCertificateSHA256: [Data]
    let requiresPeerAuthentication: Bool
    let trustUnrecognizedPeer: (@Sendable (Data) -> Bool)?

    public var localCertificateSHA256: Data { identity.certificateSHA256 }

    public init(
        identity: ControlTLSIdentity,
        trustedPeerCertificateSHA256: [Data],
        requiresPeerAuthentication: Bool,
        trustUnrecognizedPeer: (@Sendable (Data) -> Bool)? = nil
    ) throws {
        guard trustedPeerCertificateSHA256.allSatisfy({ $0.count == SHA256.byteCount }) else {
            throw ControlTLSError.invalidFingerprint
        }
        guard !requiresPeerAuthentication
                || !trustedPeerCertificateSHA256.isEmpty
                || trustUnrecognizedPeer != nil else {
            throw ControlTLSError.noTrustedPeerCertificates
        }
        self.identity = identity
        self.trustedPeerCertificateSHA256 = trustedPeerCertificateSHA256
        self.requiresPeerAuthentication = requiresPeerAuthentication
        self.trustUnrecognizedPeer = trustUnrecognizedPeer
    }
}

public func readInputLeapSHA256Fingerprints(at url: URL) throws -> [Data] {
    let contents = try String(contentsOf: url, encoding: .utf8)
    let fingerprints = contents.split(whereSeparator: \.isNewline).compactMap { line -> Data? in
        let parts = line.split(separator: ":", maxSplits: 2)
        guard parts.count == 3, parts[0] == "v2", parts[1] == "sha256" else { return nil }
        let hex = parts[2]
        guard hex.count == SHA256.byteCount * 2 else { return nil }
        var result = Data(capacity: SHA256.byteCount)
        var index = hex.startIndex
        while index < hex.endIndex {
            let next = hex.index(index, offsetBy: 2)
            guard let byte = UInt8(hex[index..<next], radix: 16) else { return nil }
            result.append(byte)
            index = next
        }
        return result
    }
    guard !fingerprints.isEmpty else { throw ControlTLSError.invalidFingerprint }
    return fingerprints
}

public func formatInputLeapFingerprint(_ fingerprint: Data) -> String {
    fingerprint.map { String(format: "%02X", $0) }.joined(separator: ":")
}

public func trustInputLeapSHA256Fingerprint(_ fingerprint: Data, at url: URL) throws {
    guard fingerprint.count == SHA256.byteCount else { throw ControlTLSError.invalidFingerprint }
    let line = "v2:sha256:\(fingerprint.map { String(format: "%02x", $0) }.joined())"
    let existing = (try? String(contentsOf: url, encoding: .utf8)) ?? ""
    guard !existing.split(whereSeparator: \.isNewline).contains(where: { $0 == line }) else { return }

    try FileManager.default.createDirectory(
        at: url.deletingLastPathComponent(),
        withIntermediateDirectories: true
    )
    let separator = existing.isEmpty || existing.hasSuffix("\n") ? "" : "\n"
    try "\(existing)\(separator)\(line)\n".write(to: url, atomically: true, encoding: .utf8)
}

func peerCertificateSHA256(_ trust: sec_trust_t) -> Data? {
    let platformTrust = sec_trust_copy_ref(trust).takeRetainedValue()
    guard
        let chain = SecTrustCopyCertificateChain(platformTrust) as? [SecCertificate],
        let leafCertificate = chain.first
    else {
        return nil
    }
    return Data(SHA256.hash(data: SecCertificateCopyData(leafCertificate) as Data))
}

private final class PeerFpCache: @unchecked Sendable {
    // 线程安全指纹缓存
    private let lock = NSLock()
    private var fingerprints: Set<Data>

    init(initial: [Data]) {
        self.fingerprints = Set(initial)
    }

    func contains(_ fingerprint: Data) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return fingerprints.contains { constantTimeEqual(fingerprint, $0) }
    }

    func insert(_ fingerprint: Data) {
        lock.lock()
        defer { lock.unlock() }
        fingerprints.insert(fingerprint)
    }
}

func makeControlParameters(_ configuration: ControlTLSConfiguration?) throws -> NWParameters {
    let tcpOptions = NWProtocolTCP.Options()
    tcpOptions.noDelay = true
    guard let configuration else { return NWParameters(tls: nil, tcp: tcpOptions) }
    try configuration.identity.unlockForTLS()
    guard let protocolIdentity = sec_identity_create(configuration.identity.identity) else {
        throw ControlTLSError.identityCreationFailed(errSecParam)
    }

    let tlsOptions = NWProtocolTLS.Options()
    let securityOptions = tlsOptions.securityProtocolOptions
    sec_protocol_options_set_local_identity(securityOptions, protocolIdentity)
    sec_protocol_options_set_peer_authentication_required(
        securityOptions,
        configuration.requiresPeerAuthentication
    )

    if configuration.requiresPeerAuthentication {
        let cache = PeerFpCache(initial: configuration.trustedPeerCertificateSHA256)
        let trustUnrecognizedPeer = configuration.trustUnrecognizedPeer
        sec_protocol_options_set_verify_block(securityOptions, { _, trust, completion in
            guard let actualFingerprint = peerCertificateSHA256(trust) else {
                completion(false)
                return
            }
            if cache.contains(actualFingerprint) {
                completion(true)
                return
            }
            if trustUnrecognizedPeer?(actualFingerprint) == true {
                cache.insert(actualFingerprint)
                completion(true)
                return
            }
            completion(false)
        }, DispatchQueue(label: "inputleap.control.tls.verify"))
    }

    return NWParameters(tls: tlsOptions, tcp: tcpOptions)
}
