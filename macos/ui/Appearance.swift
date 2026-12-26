import SwiftUI

extension Color {
    init(rgb: UInt32) {
        self.init(red:Double((rgb >> 16) & 255)/255,green:Double((rgb >> 8) & 255)/255,blue:Double(rgb & 255)/255)
    }
    static func theme(_ light: UInt32, _ dark: UInt32) -> Color {
        Color(nsColor:NSColor(name:nil) { appearance in
            NSColor(Color(rgb:appearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua ? dark : light))
        })
    }
    static let pine = Color.theme(0x096952,0x76DAB7)
    static let ink = Color.theme(0x122F30,0xE6F4EF)
    static let muted = Color.theme(0x526C6A,0xACC4C0)
    static let wash = Color.theme(0xF4F7F5,0x142221)
    static let panel = Color.theme(0xFFFFFF,0x1C2D2C)
    static let edge = Color.theme(0xDCE6E1,0x364844)
    static let leaf = Color.theme(0xE2F3EC,0x234540)
    static let amberInk = Color.theme(0x955515,0xFFCE83)
    static let amberWash = Color.theme(0xFFF6E7,0x3C3427)
    static let action = Color(rgb:0x096650)
}

struct ActionStyle: ButtonStyle {
    var primary = false
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size:14,weight:.semibold))
            .lineLimit(1).foregroundStyle(primary ? Color.white : .pine)
            .padding(.horizontal,17).frame(minHeight:39)
            .background(primary ? Color.action : Color.panel,in:RoundedRectangle(cornerRadius:11))
            .overlay(RoundedRectangle(cornerRadius:11).stroke(primary ? Color.clear : .pine.opacity(0.35)))
            .contentShape(RoundedRectangle(cornerRadius:11))
            .opacity(enabled ? (configuration.isPressed ? 0.72 : 1) : 0.48)
    }
}

struct ActionButton: View {
    var label: String
    var symbol: String
    var primary: Bool
    let perform: () -> Void
    init(_ label: String, _ symbol: String, primary: Bool = true, perform: @escaping () -> Void) {
        self.label = label
        self.symbol = symbol
        self.primary = primary
        self.perform = perform
    }
    var body: some View {
        Button(action:perform) {
            HStack(spacing:7) { Image(systemName:symbol); Text(label) }
        }.buttonStyle(ActionStyle(primary:primary)).fixedSize()
    }
}

struct Card<Content: View>: View {
    @ViewBuilder var content: () -> Content
    var body: some View {
        VStack(alignment:.leading,spacing:0) { content() }
            .padding(.horizontal,22).frame(maxWidth:.infinity,alignment:.leading)
            .background(Color.panel,in:RoundedRectangle(cornerRadius:19))
            .overlay(RoundedRectangle(cornerRadius:19).stroke(Color.edge,lineWidth:1))
    }
}

struct ActionRow<Controls: View>: View {
    var icon: String
    var heading: String
    var detail: String
    var attention: Bool = false
    @ViewBuilder var buttons: () -> Controls
    var body: some View {
        HStack(spacing:14) {
            Image(systemName:icon).font(.system(size:19,weight:.medium))
                .foregroundStyle(attention ? Color.amberInk : .pine)
                .frame(width:42,height:42)
                .background(attention ? Color.amberWash : .leaf,in:Circle())
                .accessibilityHidden(true)
            VStack(alignment:.leading,spacing:5) {
                Text(heading).font(.system(size:16,weight:.semibold)).foregroundStyle(Color.ink)
                    .lineLimit(2).truncationMode(.middle).help(heading)
                Text(detail).font(.system(size:13)).foregroundStyle(Color.muted)
                    .lineSpacing(3).fixedSize(horizontal:false,vertical:true)
            }
            Spacer(minLength:4)
            HStack(spacing:10) { buttons() }
        }.padding(.vertical,21)
    }
}

struct Hint: View {
    var symbol: String
    var text: String
    var warning = false
    var body: some View {
        HStack(alignment:.firstTextBaseline,spacing:8) {
            Image(systemName:symbol)
            Text(text).fixedSize(horizontal:false,vertical:true)
        }.font(.system(size:13)).foregroundStyle(warning ? Color.amberInk : .muted)
    }
}

struct DividerLine: View {
    var body: some View { Rectangle().fill(Color.edge).frame(height:1) }
}

// Draw the scenery as vector shapes, scaled to the live window. No runtime
// downloads, browser view, or bitmap background are needed.
private struct Hills: View {
    var body: some View {
        Canvas { context, size in
            let width = size.width
            let height = size.height
            func pt(_ x: CGFloat,_ y: CGFloat) -> CGPoint { CGPoint(x:width*x,y:height*y) }
            func fill(_ path: Path,_ rgb: UInt32,_ opacity: Double = 1) {
                context.fill(path,with:.color(Color(rgb:rgb).opacity(opacity)))
            }
            let center = pt(0.725,0.46)
            for (r,color,opacity) in [(0.56,UInt32(0xFCE8AD),0.06),(0.44,0xFCE8AD,0.11),(0.295,0xFFDEA2,1.0)] {
                let radius = height * r
                fill(Path(ellipseIn:CGRect(x:center.x-radius,y:center.y-radius,width:radius*2,height:radius*2)),color,opacity)
            }
            for (x,y) in [(0.42,0.24),(0.49,0.16),(0.535,0.245)] {
                let location = pt(x,y)
                var bird = Path()
                bird.move(to:CGPoint(x:location.x-9,y:location.y-3))
                bird.addQuadCurve(to:CGPoint(x:location.x,y:location.y+2),control:CGPoint(x:location.x-3,y:location.y-4))
                bird.addQuadCurve(to:CGPoint(x:location.x+10,y:location.y-4),control:CGPoint(x:location.x+3,y:location.y-4))
                context.stroke(bird,with:.color(Color(rgb:0x144D44)),style:StrokeStyle(lineWidth:1.8,lineCap:.round))
            }
            let colors: [UInt32] = [0x95BE9F,0x689F89,0x438875,0x266756,0x154E45]
            let rows: [[CGFloat]] = [
                [0.55,0.50,0.61,0.57,0.43,0.63,0.40,0.59,0.49,0.30,0.47],
                [0.61,0.58,0.52,0.66,0.51,0.65,0.58,0.67,0.55,0.43,0.52],
                [0.65,0.61,0.56,0.72,0.62,0.71,0.76,0.70,0.63,0.58,0.61],
                [0.47,0.55,0.51,0.60,0.74,0.79,0.83,0.79,0.74,0.59,0.46],
                [0.65,0.69,0.64,0.75,0.82,0.87,0.89,0.94,0.83,0.76,0.61]
            ]
            for (index,row) in rows.enumerated() {
                var hill = Path()
                hill.move(to:pt(0,1))
                hill.addLine(to:pt(0,row[0]))
                for i in 1..<row.count {
                    let x = CGFloat(i)/10
                    hill.addCurve(to:pt(x,row[i]),control1:pt(x-0.07,row[i-1]),control2:pt(x-0.03,row[i]))
                }
                hill.addLine(to:pt(1,1))
                hill.closeSubpath()
                fill(hill,colors[index])
            }
            var river = Path()
            river.move(to:pt(0.76,0.708))
            river.addCurve(to:pt(0.69,0.829),control1:pt(0.85,0.74),control2:pt(0.54,0.775))
            river.addCurve(to:pt(0.515,1),control1:pt(0.92,0.86),control2:pt(0.525,0.87))
            river.addLine(to:pt(0.79,1))
            river.addCurve(to:pt(0.72,0.817),control1:pt(0.71,0.93),control2:pt(0.96,0.846))
            river.addCurve(to:pt(0.76,0.708),control1:pt(0.58,0.80),control2:pt(0.85,0.74))
            river.closeSubpath()
            context.fill(river,with:.linearGradient(Gradient(colors:[Color(rgb:0xFFDF9A),Color(rgb:0xB3D7A3)]),
                                                    startPoint:pt(0.75,0.70),endPoint:pt(0.61,1)))
            func pine(_ x: CGFloat,_ foot: CGFloat,_ scale: CGFloat,_ rgb: UInt32) {
                let base = pt(x,foot)
                let h = height*scale
                var tree = Path()
                for j in 0..<3 {
                    let ratio = CGFloat(j)
                    let tip = base.y - h*(1-ratio*0.216)
                    let w = h*(0.135+ratio*0.04)
                    tree.move(to:CGPoint(x:base.x,y:tip))
                    tree.addLine(to:CGPoint(x:base.x+w,y:tip+h*0.49))
                    tree.addLine(to:CGPoint(x:base.x-w,y:tip+h*0.49))
                    tree.closeSubpath()
                }
                tree.addRect(CGRect(x:base.x-h*0.025,y:base.y-h*0.29,width:h*0.05,height:h*0.3))
                fill(tree,rgb)
            }
            for i in 0..<14 {
                let edge = CGFloat(i)/14
                pine(0.805+edge*0.21,0.65-edge*0.18,0.16+CGFloat(i%5)*0.018,0x246254)
            }
            var bank = Path()
            bank.move(to:pt(0,0.69))
            bank.addQuadCurve(to:pt(0.52,1),control:pt(0.37,0.72))
            bank.addLine(to:pt(0,1))
            bank.closeSubpath()
            bank.move(to:pt(0.805,1))
            bank.addQuadCurve(to:pt(1,0.68),control:pt(0.86,0.86))
            bank.addLine(to:pt(1,1))
            bank.closeSubpath()
            fill(bank,0x103F3B)
            for (x,y,h) in [(0.29,0.89,0.45),(0.35,0.92,0.30),(0.385,0.91,0.20),(0.43,0.97,0.29),
                            (0.91,0.90,0.34),(0.96,0.81,0.45),(0.995,0.76,0.59)] { pine(x,y,h,0x103F3B) }
        }
    }
}

struct Banner: View {
    var badge, title, detail, symbol: String
    var success = false
    var cancel: (() -> Void)? = nil
    var body: some View {
        ZStack(alignment:.leading) {
            Color(rgb:0x103F3B)
            HStack(spacing:0) {
                Spacer(minLength:0)
                Hills().background(LinearGradient(colors:[Color(rgb:0x103F3B),Color(rgb:0x41957E)],startPoint:.leading,endPoint:.trailing))
                    .frame(maxWidth:550)
            }
            LinearGradient(stops:[.init(color:Color(rgb:0x103F3B),location:0.26),
                                  .init(color:Color(rgb:0x103F3B).opacity(0.87),location:0.43),
                                  .init(color:.clear,location:0.76)],startPoint:.leading,endPoint:.trailing)
            GeometryReader { frame in
                VStack(alignment:.leading,spacing:11) {
                    HStack(spacing:7) {
                        Circle().fill(Color(rgb:success ? 0x8FF0AE : 0xFFDD9D)).frame(width:7,height:7)
                        Text(badge).font(.system(size:13,weight:.medium))
                    }.padding(.horizontal,12).padding(.vertical,6)
                        .background(.white.opacity(0.12),in:Capsule())
                    Text(title).font(.system(size:31,weight:.bold)).lineLimit(1)
                        .truncationMode(.middle).minimumScaleFactor(0.78).help(title)
                    HStack(spacing:7) {
                        Image(systemName:symbol)
                        Text(detail).lineLimit(1).truncationMode(.middle).help(detail)
                    }.font(.system(size:14)).foregroundStyle(.white.opacity(0.88))
                }
                .foregroundStyle(.white).frame(width:frame.size.width*0.61,height:frame.size.height,alignment:.leading)
                .padding(.leading,30)
            }
            if let cancel {
                VStack {
                    HStack {
                        Spacer()
                        Button(action:cancel) {
                            HStack(spacing:6) { Image(systemName:"xmark"); Text("取消锁定") }
                                .font(.system(size:13,weight:.medium)).foregroundStyle(.white)
                                .padding(.horizontal,13).padding(.vertical,8)
                                .background(Color(rgb:0x083B35).opacity(0.83),in:Capsule())
                                .overlay(Capsule().stroke(.white.opacity(0.26)))
                        }.buttonStyle(.plain)
                    }
                    Spacer()
                }.padding(17)
            }
        }.frame(height:178).clipShape(RoundedRectangle(cornerRadius:20))
    }
}
