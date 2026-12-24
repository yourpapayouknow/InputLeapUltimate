import SwiftUI

struct AboutDialogView: View {
    @Binding var isPresented: Bool

    // 显示应用版本与版权信息。
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Spacer()
                Image("about", bundle: AppResources.bundle)
                    .resizable()
                    .scaledToFit()
                    .frame(height: 90)
                Spacer()
            }

            Text("""
            Keyboard and mouse sharing application. Cross platform and open source.

            Copyright © 2022-2024 InputLeap Developers
            Copyright © 2018 Debauchee Open Source Group
            Copyright © 2012-2016 Symless Ltd.
            Copyright © 2002-2012 Chris Schoeneman, Nick Bolton, Volker Lanz.

            InputLeap is released under the GNU General Public License (GPLv2).

            InputLeap is based on CosmoSynergy by Richard Lee and Adam Feder.
            The InputLeap GUI is based on QSynergy by Volker Lanz.
            """)
            .fixedSize(horizontal: false, vertical: true)

            Spacer(minLength: 20)

            HStack {
                Text("Version:")
                Text("1.1.2")
                Spacer()
            }

            HStack {
                Spacer()
                Button("Ok") { isPresented = false }
                    .keyboardShortcut(.defaultAction)
                    .glassButtonStyle(prominent: true)
            }
        }
        .padding(14)
        .frame(width: 430)
    }
}
