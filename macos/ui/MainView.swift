import SwiftUI

struct MainView: View {
    @EnvironmentObject var model: DesktopModel
    var body: some View {
        VStack(spacing:0) {
            TopBar()
            DividerLine()
            ScrollView {
                VStack(alignment:.leading,spacing:17) {
                    if !model.startupError.isEmpty {
                        Card {
                            ActionRow(icon:"exclamationmark.triangle",heading:"无法读取本机记录",detail:model.startupError,attention:true) {
                                ActionButton("重试","arrow.clockwise") { model.start() }
                            }
                        }
                    } else {
                        if !model.vaultWarning.isEmpty {
                            Card {
                                ActionRow(icon:"key",heading:"暂时只能使用离线文件",detail:model.vaultWarning,attention:true) {
                                    ActionButton("重试","arrow.clockwise") { model.retryOpening() }
                                }
                            }
                        }
                        Group {
                            if model.page == .local { LocalView() } else { FriendsView() }
                        }.disabled(!model.ready)
                    }
                }.frame(maxWidth:1060).padding(.horizontal,31).padding(.vertical,24)
                    .frame(maxWidth:.infinity)
            }
            if !model.message.isEmpty || model.busy {
                HStack(spacing:9) {
                    if model.busy { ProgressView().controlSize(.small) }
                    Text(model.message.isEmpty ? "正在处理…" : model.message)
                        .lineLimit(2).font(.system(size:13))
                    Spacer()
                    if !model.message.isEmpty {
                        Button { model.message = "" } label: { Image(systemName:"xmark") }
                            .buttonStyle(.plain).accessibilityLabel("关闭提示")
                    }
                }.foregroundStyle(Color.pine).padding(.horizontal,30).padding(.vertical,12).background(Color.leaf)
            }
        }.frame(minWidth:780,minHeight:588)
            .background(Color.wash).tint(Color.pine)
            .sheet(isPresented:$model.devices) { DeviceView().environmentObject(model) }
            .sheet(isPresented:$model.showStar) { StarView().environmentObject(model) }
    }
}

private struct TopBar: View {
    @EnvironmentObject var model: DesktopModel
    var body: some View {
        HStack(spacing:12) {
            HStack(spacing:10) {
                Image(systemName:"link").font(.system(size:21,weight:.bold)).foregroundStyle(.white)
                    .frame(width:37,height:37).background(Color.action,in:RoundedRectangle(cornerRadius:11))
                Text("PactLock").font(.system(size:23,weight:.bold,design:.rounded)).foregroundStyle(Color.ink)
            }
            Spacer(minLength:3)
            tab(.local,"锁定本机程序","desktopcomputer")
            tab(.friend,"代管朋友程序","person.2")
            Spacer(minLength:3)
            Button { model.devices = true } label: {
                HStack(spacing:6) {
                    Circle().fill(model.online ? Color.pine : Color.orange).frame(width:7,height:7)
                    Text("朋友设备")
                }.font(.system(size:13,weight:.medium)).foregroundStyle(Color.ink)
                    .padding(.horizontal,11).frame(height:33).background(Color.wash,in:Capsule())
            }.buttonStyle(.plain).help(model.status + " · 配对与设备管理")
            Button { model.showStar = true } label: {
                HStack(spacing:6) { Image(systemName:"star"); Text("Star") }
                    .font(.system(size:13,weight:.semibold)).frame(height:32).padding(.horizontal,10)
                    .foregroundStyle(Color.amberInk).background(Color.amberWash,in:RoundedRectangle(cornerRadius:10))
            }.buttonStyle(.plain)
        }.padding(.horizontal,28).frame(height:74).background(Color.panel)
    }
    private func tab(_ page: Page,_ label: String,_ symbol: String) -> some View {
        let selected = model.page == page
        return Button { model.page = page } label: {
            HStack(spacing:8) {
                Image(systemName:symbol)
                Text(label)
                if page == .friend && model.pending > 0 {
                    Text(String(model.pending)).font(.system(size:11,weight:.bold)).foregroundStyle(.white)
                        .padding(.horizontal,6).padding(.vertical,2).background(Color.action,in:Capsule())
                }
            }.font(.system(size:15,weight:selected ? .semibold : .regular)).lineLimit(1)
                .foregroundStyle(selected ? Color.pine : .muted)
                .padding(.horizontal,7).frame(height:74)
                .overlay(alignment:.bottom) {
                    if selected { Capsule().fill(Color.pine).frame(height:3) }
                }
                .contentShape(Rectangle())
        }.buttonStyle(.plain).accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct StarView: View {
    @EnvironmentObject var model: DesktopModel
    var body: some View {
        VStack(spacing:17) {
            Image(systemName:"heart").font(.system(size:38,weight:.medium)).foregroundStyle(Color.pine)
            Text("喜欢 PactLock 吗？").font(.system(size:23,weight:.bold))
            Text("PactLock 免费开源。如果它帮到了你，欢迎在 GitHub 上给项目一颗 Star。")
                .multilineTextAlignment(.center).font(.system(size:14)).foregroundStyle(Color.muted)
            ActionButton("Star on GitHub","star") { model.star() }
            Button("暂时跳过") { model.showStar = false }.buttonStyle(.plain).keyboardShortcut(.cancelAction)
        }.frame(width:360).padding(34).background(Color.panel)
    }
}
