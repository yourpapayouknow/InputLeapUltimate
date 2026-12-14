import SwiftUI

// 玻璃卡片：macOS 26 用液态玻璃，旧系统降级为半透明材质卡片。
struct GlassCard<Content: View>: View {
    var cornerRadius: CGFloat = 14
    private let content: Content

    init(cornerRadius: CGFloat = 14, @ViewBuilder content: () -> Content) {
        self.cornerRadius = cornerRadius
        self.content = content()
    }

    var body: some View {
        if #available(macOS 26.0, *) {
            content.glassEffect(.regular, in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
        } else {
            content
                .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                        .strokeBorder(Color.primary.opacity(0.08), lineWidth: 0.5)
                )
        }
    }
}

// 分组框样式：用玻璃卡片承载标题与内容。
struct GlassGroupBoxStyle: GroupBoxStyle {
    func makeBody(configuration: Configuration) -> some View {
        GlassCard(cornerRadius: 14) {
            VStack(alignment: .leading, spacing: 6) {
                configuration.label
                configuration.content
            }
            .padding(10)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

extension View {
    // 按钮玻璃样式：macOS 26 用系统玻璃按钮，旧系统保持默认样式。
    @ViewBuilder func glassButtonStyle(prominent: Bool = false) -> some View {
        if #available(macOS 26.0, *) {
            if prominent {
                buttonStyle(.glassProminent)
            } else {
                buttonStyle(.glass)
            }
        } else {
            self
        }
    }

    // 窗口标准材质底 + 隐藏工具栏背景与分隔线：由系统统一绘制标题栏、红绿灯与窗口背景。
    @ViewBuilder func glassWindowChrome() -> some View {
        if #available(macOS 15.0, *) {
            self
                .containerBackground(.regularMaterial, for: .window)
                .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        } else {
            self
        }
    }
}
