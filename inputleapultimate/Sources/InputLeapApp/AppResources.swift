import Foundation

enum AppResources {
    // 读取标准 App Bundle 或 SwiftPM 构建目录中的资源包。
    static let bundle: Bundle = {
        let name = "inputleapultimate_InputLeapApp.bundle"
        if let resourceURL = Bundle.main.resourceURL,
           let bundle = Bundle(url: resourceURL.appendingPathComponent(name)) {
            return bundle
        }
        return .module
    }()
}
