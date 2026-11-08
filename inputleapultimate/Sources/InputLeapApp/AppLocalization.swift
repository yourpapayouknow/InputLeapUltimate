import Foundation

enum AppLocalization {
    // 读取简体中文本地化资源。
    private static let simplifiedChineseBundle: Bundle = {
        let path = AppResources.bundle.path(forResource: "zh-Hans", ofType: "lproj")
            ?? AppResources.bundle.path(forResource: "zh-hans", ofType: "lproj")
        guard let path, let bundle = Bundle(path: path) else { return AppResources.bundle }
        return bundle
    }()

    static func locale(for language: String) -> Locale {
        switch language {
        case "English": Locale(identifier: "en")
        case "简体中文": Locale(identifier: "zh-Hans")
        default: .current
        }
    }

    static func text(_ key: String, language: String) -> String {
        text(key, locale: locale(for: language))
    }

    static func text(_ key: String, locale: Locale) -> String {
        let identifier = locale.identifier.lowercased()
        guard identifier.hasPrefix("zh-hans") || identifier.hasPrefix("zh_cn") else { return key }
        return simplifiedChineseBundle.localizedString(forKey: key, value: key, table: nil)
    }
}
