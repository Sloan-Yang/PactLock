import SwiftUI

struct DeviceView: View {
    @EnvironmentObject var model: DesktopModel
    @State private var code = ""
    @State private var alias = ""
    @State private var copied = false
    var body: some View {
        VStack(alignment:.leading,spacing:0) {
            HStack {
                Text("朋友设备").font(.system(size:21,weight:.bold)).foregroundStyle(Color.ink)
                Spacer()
                Circle().fill(model.online ? Color.pine : .orange).frame(width:7,height:7)
                Text(model.status).font(.system(size:13)).foregroundStyle(Color.muted)
                Button { model.devices = false } label: {
                    Image(systemName:"xmark").font(.system(size:12,weight:.medium))
                        .frame(width:28,height:28).background(Color.wash,in:Circle())
                }.buttonStyle(.plain).keyboardShortcut(.cancelAction).accessibilityLabel("关闭").padding(.leading,10)
            }.padding(.horizontal,25).frame(height:68).background(Color.panel)
            DividerLine()
            ScrollView {
                VStack(alignment:.leading,spacing:15) {
                    if !model.vaultWarning.isEmpty {
                        Hint(symbol:"key",text:model.vaultWarning,warning:true)
                        ActionButton("重新打开钥匙串","arrow.clockwise") { model.retryOpening() }
                    } else {
                        Card {
                            if let contact = model.data.candidate { confirmation(contact) }
                            else if let intent = model.data.intent { invitation(intent) }
                            else { newPair }
                        }
                        if let trial = model.data.trial { rehearsal(trial) }
                        Text("已配对 · \(model.data.contacts.count)").font(.system(size:15,weight:.semibold)).foregroundStyle(Color.ink)
                        if model.data.contacts.isEmpty {
                            Hint(symbol:"person.2",text:"配对后，两台设备都可以发起或代管委托，以后无需再次输入配对码。")
                        } else {
                            ForEach(model.data.contacts) { PeerRow(peer:$0) }
                        }
                    }
                }.padding(22).frame(maxWidth:.infinity,alignment:.leading).disabled(!model.ready)
            }
            DividerLine()
            HStack {
                if model.busy { ProgressView().controlSize(.small) }
                if !model.message.isEmpty {
                    Text(model.message).lineLimit(2)
                } else if !model.data.device.isEmpty {
                    Text("本机设备 · " + String(model.data.device.prefix(16))).textSelection(.enabled)
                }
                Spacer()
                Button("完成") { model.devices = false }.controlSize(.large)
            }.font(.system(size:13)).foregroundStyle(Color.muted)
                .padding(.horizontal,22).frame(height:58).background(Color.panel)
        }.frame(width:636,height:556).background(Color.wash).tint(Color.pine)
            .onChange(of:model.data.candidate?.id) { _ in alias = ""; code = ""; copied = false }
    }
    private var newPair: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack {
                VStack(alignment:.leading,spacing:5) {
                    Text("邀请朋友").font(.system(size:16,weight:.semibold))
                    Text("生成一次性配对码，让朋友在另一台设备输入。")
                        .font(.system(size:13)).foregroundStyle(Color.muted)
                }
                Spacer()
                ActionButton("生成配对码","qrcode") { model.run { try await $0.invite() } }
            }
            DividerLine()
            Text("已有朋友的配对码").font(.system(size:16,weight:.semibold))
            HStack(spacing:9) {
                TextField("输入 12 位配对码",text:$code)
                    .font(.system(size:15,design:.monospaced)).textFieldStyle(.roundedBorder)
                    .controlSize(.large).onSubmit { claim() }
                Button { readCode() } label: {
                    Image(systemName:"photo").font(.system(size:16)).frame(width:28,height:30)
                }.buttonStyle(.plain).help("从图片识别二维码").accessibilityLabel("从图片识别二维码")
                ActionButton("连接朋友","link",primary:false) { claim() }.disabled(code.isEmpty)
            }
        }.padding(.vertical,21).foregroundStyle(Color.ink)
    }
    private func claim() {
        let input = code
        model.run { try await $0.claim(input) }
    }
    private func readCode() {
        guard let file = FilePanels.open("选择 PactLock 二维码图片",ext:"image") else { return }
        do { code = try PairCode.read(file) } catch { model.showError(error) }
    }
    private func invitation(_ intent: PairIntent) -> some View {
        HStack(spacing:20) {
            if let raw = intent.code, let image = PairCode.qr(raw) {
                Image(decorative:image,scale:1).interpolation(.none).resizable()
                    .frame(width:120,height:120).padding(16)
                    .background(Color.white,in:RoundedRectangle(cornerRadius:12))
                    .overlay(RoundedRectangle(cornerRadius:12).stroke(Color.edge))
            }
            VStack(alignment:.leading,spacing:12) {
                if let raw = intent.code {
                    Text("请朋友输入配对码或扫码").font(.system(size:15,weight:.semibold))
                    Text(PairCode.grouped(raw)).font(.system(size:25,weight:.bold,design:.monospaced))
                        .foregroundStyle(Color.pine).textSelection(.enabled)
                } else {
                    Text("正在等待双方核对").font(.system(size:16,weight:.semibold))
                }
                HStack(spacing:4) {
                    Text("有效期剩余")
                    Text(Date(timeIntervalSince1970:TimeInterval(intent.expires)),style:.timer).monospacedDigit()
                }.foregroundStyle(Color.muted).font(.system(size:13))
                HStack(spacing:14) {
                    if let raw = intent.code {
                        ActionButton(copied ? "已复制" : "复制配对码",copied ? "checkmark" : "doc.on.doc") {
                            let paste = NSPasteboard.general
                            paste.clearContents()
                            copied = paste.setString(raw,forType:.string)
                        }
                    }
                    cancelPairing
                }
            }
            Spacer(minLength:0)
        }.padding(.vertical,18).foregroundStyle(Color.ink)
    }
    private var cancelPairing: some View {
        Button("取消配对") { model.run { try await $0.cancelPairing() } }
            .buttonStyle(.plain).foregroundStyle(Color.muted)
    }
    private func confirmation(_ peer: Contact) -> some View {
        VStack(alignment:.leading,spacing:12) {
            Text(peer.confirmed ? "等待朋友确认" : "请与朋友核对设备指纹").font(.system(size:17,weight:.semibold))
            Text(peer.fingerprint).font(.system(size:26,weight:.bold,design:.monospaced)).foregroundStyle(Color.pine)
            Text("通过通话或当面核对。只有两边的四组字符完全相同时才确认。")
                .font(.system(size:13)).foregroundStyle(Color.muted)
            if !peer.confirmed {
                TextField("备注名（可选）",text:$alias).textFieldStyle(.roundedBorder).controlSize(.large)
            }
            HStack(spacing:16) {
                if !peer.confirmed {
                    ActionButton("指纹一致，确认配对","checkmark.shield") {
                        let name = alias
                        model.run { try await $0.confirm(peer.id,alias:name) }
                    }
                }
                cancelPairing
            }
        }.padding(.vertical,20).foregroundStyle(Color.ink)
    }
    private func rehearsal(_ trial: Trial) -> some View {
        let refused = model.data.denied[trial.id] != nil
        let waiting = model.data.outgoing[trial.id] != nil
        let again = !waiting && trial.pub == nil
        let label = trial.passed ? "双向签名核验通过" : refused ? "朋友已拒绝测试" :
            waiting ? "正在等待朋友确认" : again ? "本次测试已过期" : "回执核验通过，请测试解锁"
        return Card {
            ActionRow(icon:"checkmark.shield",heading:label,detail:"测试只验证通信和签名，不锁定真实应用。") {
                if !trial.passed && !refused && !waiting && !again {
                    ActionButton("测试解锁","lock.open") { model.run { try await $0.testRelease() } }
                }
                Button(trial.passed ? "完成" : "结束测试") { model.run { try await $0.endTest() } }.buttonStyle(.plain)
            }
        }
    }
}

private struct PeerRow: View {
    @EnvironmentObject var model: DesktopModel
    let peer: Contact
    @State private var renaming = false
    @State private var name = ""
    var body: some View {
        Card {
            if renaming {
                HStack {
                    TextField("设备备注名",text:$name).controlSize(.large).onSubmit { save() }
                    Button("取消") { renaming = false }
                    Button("保存") { save() }.buttonStyle(.borderedProminent)
                }.padding(.vertical,18)
            } else {
                ActionRow(icon:"person",heading:peer.alias,detail:"设备 " + peer.peer.short + "  ·  " + peer.fingerprint) {
                    ActionButton("测试配对","arrow.left.arrow.right",primary:false) {
                        model.run { try await $0.startTest(peer.id) }
                    }.disabled(model.data.trial != nil)
                    Menu {
                        Button("修改备注名…") { name = peer.alias; renaming = true }
                        Button("解除配对…",role:.destructive) {
                            if model.confirm("与「\(peer.alias)」解除配对？","无法再接收对方的消息。解除配对不会使已锁定的应用恢复。","解除配对") {
                                model.run { try await $0.unlink(peer.id) }
                            }
                        }
                    } label: { Image(systemName:"ellipsis.circle").font(.system(size:17)) }
                        .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().accessibilityLabel("设备操作")
                }
            }
        }
    }
    private func save() {
        let value = name
        model.run { try await $0.rename(peer.id,alias:value) }
        renaming = false
    }
}
