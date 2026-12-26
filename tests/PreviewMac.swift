#if PACT_UI_PREVIEW && PACT_TEST
import SwiftUI
import AppKit

@main @MainActor struct PreviewMac {
    static func main() throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)
        app.appearance = NSAppearance(named:.aqua)
        let model = DesktopModel()
        model.online = true
        model.status = "实时在线"
        model.data.device = String(repeating:"a",count:64)
        let root = MainView().environmentObject(model)
        try save(root,"main",924,662)
        let target = AppTarget(bundle:"/Applications/示例播放器.app",identifier:"org.example.video",executable:"Sample",
                               dev:"6",ino:"999",digest:String(repeating:"a",count:64),mode:493)
        var record = try MacRecord(target:target)
        model.selected = record.id
        record.phase = .offline
        model.data.records = [record]
        try save(root,"compact",780,588)
        record.phase = .locked
        model.data.records = [record]
        try save(root,"locked",924,662)
        model.page = .friend
        try save(root,"keeper",924,662)
        let guest = DeviceIdentity(), owner = DeviceIdentity()
        let code = DeviceIdentity.generateCode()
        var link = Link(id:Data.random(16).hex,owner:owner.id,guest:guest.id,
            invitation:DeviceIdentity.digest(code:code),signing:guest.signing,agreement:guest.agreement,
            active:false,deadline:now()+300)
        link.guest_proof = try guest.proof(link)
        link.owner_proof = try owner.proof(link)
        link.active = true
        var contact = try owner.inspect(link)
        contact.rename("我的 Windows")
        model.data.contacts = [contact]
        let second = try PactRequest(id:Data.random(28).hex,label:"演示视频播放器.exe")
        let request = RequestItem(id:Data.random(16).hex,link:link.id,raw:second.raw,expires:now()+86400)
        model.data.incoming = [request]
        let raw = try PactKey(for:record.request()).unlock.raw
        let item = Custody(id:record.id,peer:contact.peer,raw:raw,link:link.id,alias:contact.alias,phase:.locked,key:"test")
        model.data.held = [HeldItem(item,alias:nil)]
        try save(root,"inbox",824,640)
        let devices = DeviceView().environmentObject(model)
        try save(devices,"devices",636,556)
        model.data.trial = Trial(id:Data.random(28).hex,peer:contact.peer,passed:true)
        try save(devices,"rehearsal",636,556)
        model.data.trial = nil
        model.data.intent = PairIntent(digest:link.invitation,code:code,owner:true,expires:now()+300)
        try save(devices,"invite",636,556)
        let fromPicture = try PairCode.read(URL(fileURLWithPath:"preview-invite.png"))
        try require(fromPicture == code, "QR code in the pairing sheet did not round-trip.")
        print("PASS Vision scanned actual rendered QR code")
        model.data.intent?.code = nil
        model.data.candidate = contact
        try save(devices,"confirm",636,556)
        app.appearance = NSAppearance(named:.darkAqua)
        model.page = .local
        try save(root.preferredColorScheme(.dark),"dark",924,662)
    }
    private static func save<V: View>(_ content: V,_ name:String,_ width:CGFloat,_ height:CGFloat) throws {
        let view = NSHostingView(rootView:content.frame(width:width,height:height))
        view.frame = CGRect(x:0,y:0,width:width,height:height)
        view.appearance = NSApp.appearance
        view.layoutSubtreeIfNeeded()
        guard let bitmap = view.bitmapImageRepForCachingDisplay(in:view.bounds) else { throw PactError("Failed to draw \(name)") }
        view.cacheDisplay(in:view.bounds,to:bitmap)
        guard let bytes = bitmap.representation(using:.png,properties:[:]) else { throw PactError("Failed to encode \(name)") }
        try bytes.write(to:URL(fileURLWithPath:"preview-\(name).png"))
        print("PASS rendered \(name) \(bitmap.pixelsWide)×\(bitmap.pixelsHigh)")
    }
}
#endif
