import Foundation

enum AppLocalization {
    private static let simplifiedChineseBundle: Bundle = {
        guard let path = Bundle.module.path(forResource: "zh-hans", ofType: "lproj"),
              let bundle = Bundle(path: path) else { return .module }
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
