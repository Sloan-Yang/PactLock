import SwiftUI
import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
}

@main @MainActor
struct PactLockApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = DesktopModel()
    private static let mainID = "pactlock-main"

    var body: some Scene {
        Window(productTitle,id:Self.mainID) {
            MainView().environmentObject(model)
                .onAppear {
                    if let id = Bundle.main.bundleIdentifier,
                       let existing = NSRunningApplication.runningApplications(withBundleIdentifier:id)
                        .first(where:{ $0.processIdentifier != ProcessInfo.processInfo.processIdentifier && !$0.isTerminated }) {
                        existing.activate(options:[.activateAllWindows])
                        NSApp.terminate(nil)
                        return
                    }
                    model.start()
                }
        }
        .defaultSize(width:924,height:690)
        .commands {
            CommandGroup(replacing:.newItem) {}
            CommandMenu("委托") {
                Button("选择本机应用…") { model.chooseApplication() }
                    .keyboardShortcut("o").disabled(!model.ready || model.devices)
                Button("朋友设备…") { model.devices = true }
                    .keyboardShortcut("p").disabled(!model.ready || model.showStar)
            }
        }
        MenuBarExtra {
            StatusActions(model:model,window:Self.mainID)
        } label: {
            Label(productTitle,systemImage:model.pending == 0 ? "link" : "person.crop.circle.badge.exclamationmark")
        }
    }
}

private struct StatusActions: View {
    @Environment(\.openWindow) private var openWindow
    @ObservedObject var model: DesktopModel
    let window: String
    private func show(_ page: Page) {
        model.page = page
        NSApp.activate(ignoringOtherApps:true)
        openWindow(id:window)
    }
    var body: some View {
        Text(model.status)
        Button("显示主窗口") { show(model.page) }
        Button(model.pending == 0 ? "代管朋友程序" : "处理 \(model.pending) 条申请") { show(.friend) }
        Divider()
        Toggle("分享使用统计", isOn:Binding(get:{ model.shareUsage }, set:{ model.changeUsage($0) }))
        Button("退出 PactLock") { NSApp.terminate(nil) }.keyboardShortcut("q")
    }
}
