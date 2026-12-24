import AppKit
import SwiftUI

// How urgent a remaining allowance is. Colour, warning mark and background all follow this one level.
enum Level: Equatable {
    case none, ok, low, critical
    static func of(_ remaining:Double?,limit:Int) -> Level {
        guard let remaining else {return .none}
        return remaining<=Double(limit) ? .critical : remaining<=30 ? .low : .ok
    }
}
// One quota window, worked out once and drawn by every placement.
struct Slot: Equatable {
    var remaining:Double?
    var level=Level.none
    var value="—"
    var countdown=""
    var clock=""
    var stale=false
    // Shown instead of the times when there is no number.
    var note:String?
    static func make(_ meter:Meter?,limit:Int,widget:WidgetPreferences,note:String?,now:Int) -> Slot {
        guard let meter,meter.reset>now else {return Slot(note:note)}
        return Slot(remaining:meter.remaining,level:.of(meter.remaining,limit:limit),value:widget.percent(meter.remaining),
                    countdown:WidgetPreferences.duration(meter.reset-now),clock:widget.clock(Date(timeIntervalSince1970:Double(meter.reset))),
                    stale:!(0...900).contains(now-meter.seen))
    }
}
extension Model {
    func slot(_ j:Int,weekly:Bool=false,now:Int=timestamp()) -> Slot {
        let v=values[j]
        let note=weekly ? nil : j==1 && profile==0 ? claudeStatus?.brief ?? "No reading" : "No reading"
        return Slot.make(weekly ? v.week : v.short,limit:options.lowThreshold,widget:options.widget,note:note,now:now)
    }
    var orderedAgents:[Int] { Self.order(options.visibleAgents,options.widget.order ?? "codex",values.map{$0.short.flatMap{$0.reset>timestamp() ? $0.remaining : nil}}) }
    static func order(_ agents:[Int],_ order:String,_ left:[Double?]) -> [Int] {
        switch order {
        case "claude":return agents.sorted(by:>)
        case "lowest":return agents.sorted{(left[$0] ?? 101,$0)<(left[$1] ?? 101,$1)}
        default:return agents
        }
    }
}
struct Palette {
    var light:Bool
    // At least 4.5:1 on the bar in both themes.
    func ink(_ level:Level) -> Color {
        switch level {
        case .none:return .secondary
        case .ok:return Color(hex:light ? 0x17704F : 0x6EDCAB)
        case .low:return Color(hex:light ? 0x8A4B00 : 0xFFCA70)
        case .critical:return Color(hex:light ? 0xB3203A : 0xFF8E9C)
        }
    }
}
struct Bar: View {
    var slot:Slot
    var used:Bool
    var height:CGFloat
    @Environment(\.colorScheme) private var scheme
    var body:some View {
        let shown=slot.remaining.map{used ? 100-$0 : $0} ?? 0
        GeometryReader {g in
            ZStack(alignment:.leading) {
                Capsule().fill(Color.primary.opacity(0.14))
                if shown>0 {Capsule().fill(Palette(light:scheme == .light).ink(slot.level)).frame(width:g.size.width*min(1,shown/100))}
            }
        }.frame(height:height).opacity(slot.stale ? 0.5 : 1).accessibilityHidden(true)
    }
}
// One provider beside the Dock or in the floating bar: the icon at full height, then one or two rows to its right.
// detail: 0 everything, 1 no clock time, 2 no line bar, 3 no countdown, 4 percentages only.
struct BarItem: View {
    @ObservedObject var model:Model
    var j:Int
    var height:CGFloat
    var detail=0
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast
    static let twoRows:CGFloat=34
    private var w:WidgetPreferences {model.options.widget}
    private var k:CGFloat {height>=Self.twoRows ? height/40 : min(1,height/28)}
    private var text:CGFloat {k*CGFloat(model.options.fontScale)/100}
    private var quiet:Color {contrast == .increased ? .primary : .secondary}
    private var edge:Bool {model.options.showBars && w.lineBars=="edge"}
    private var two:Bool {height>=Self.twoRows && w.weekly}
    private func label(_ s:String,_ size:CGFloat=11) -> some View {
        Text(s).font(model.options.font(size*k)).monospacedDigit().foregroundStyle(quiet).lineLimit(1).fixedSize()
    }
    private func percent(_ s:Slot,_ size:CGFloat=12) -> some View {
        Text(s.value).font(model.options.font(size*k,weight:.semibold)).monospacedDigit().lineLimit(1).fixedSize()
            .foregroundStyle(s.level == .low || s.level == .critical ? Palette(light:scheme == .light).ink(s.level) : s.level == .none ? quiet : .primary)
            .opacity(s.stale ? 0.5 : 1)
    }
    private func times(_ s:Slot,clock:Bool) -> String {
        if let note=s.note {return note}
        return [w.countdown && detail<3 ? s.countdown : "",clock && model.options.showReset && detail<1 ? s.clock : ""].filter{!$0.isEmpty}.joined(separator:" · ")
    }
    private func row(_ name:String,_ s:Slot,clock:Bool) -> some View {
        HStack(spacing:6*k) {
            if detail<4 {label(name).frame(width:18*text,alignment:.leading)}
            percent(s).frame(minWidth:32*text,alignment:.trailing)
            if model.options.showBars && !edge && detail<2 {Bar(slot:s,used:w.showUsed==true,height:4*k).frame(width:34*k)}
            let time=times(s,clock:clock)
            if !time.isEmpty && (detail<4 || s.note != nil) {label(time)}
        }
    }
    @ViewBuilder private var rows:some View {
        let short=model.slot(j), week=model.slot(j,weekly:true)
        VStack(alignment:.leading,spacing:k) {
            if w.layout=="headline" {
                HStack(alignment:.firstTextBaseline,spacing:4*k) {
                    percent(short,15)
                    if detail<4 {label(w.mode)}
                    if w.weekly && detail<4 {label("·");percent(week,11);label("week")}
                }
                if height>=Self.twoRows {
                    let time=times(short,clock:true)
                    if !time.isEmpty && (detail<3 || short.note != nil) {label(short.note==nil ? (detail<2 ? "Resets in " : "")+time : time)}
                }
            } else {
                row("5h",short,clock:true)
                if two {row("Wk",week,clock:false)}
            }
        }
    }
    var body:some View {
        let warned=w.indicator && model.warning(j) != nil
        HStack(spacing:8*k) {
            if !w.hideLogo || !w.names {Tile(j:j,size:max(14,height-(edge ? 14 : 12)))}
            if w.names && detail<4 {label(shortNames[j],12)}
            rows
            if warned {
                Image(systemName:"exclamationmark.triangle.fill").font(.system(size:10*k))
                    .foregroundStyle(Palette(light:scheme == .light).ink(model.slot(j).level == .critical ? .critical : .low))
            }
        }
        .padding(.horizontal,8*k).frame(height:height)
        .background(QuotaFill(enabled:model.lowFill(j),pulse:w.fill=="pulse",color:Palette(light:scheme == .light).ink(.critical)))
        .overlay(alignment:.top) {if edge {Bar(slot:model.slot(j),used:w.showUsed==true,height:3).padding(.horizontal,8*k).padding(.top,1)}}
        .overlay(alignment:.bottom) {if edge && w.weekly {Bar(slot:model.slot(j,weekly:true),used:w.showUsed==true,height:3).padding(.horizontal,8*k).padding(.bottom,1)}}
        .contentShape(Rectangle())
    }
}
struct BarStrip: View {
    @ObservedObject var model:Model
    var height:CGFloat
    var detail=0
    var tap:(Int)->Void={_ in}
    var hover:(Int,Bool)->Void={_,_ in}
    static let details=6
    var body:some View {
        // The last step keeps one readable provider when the corner beside the Dock is too narrow for two.
        let agents=detail>4 ? Array(Model.order(model.options.visibleAgents,"lowest",model.values.map{$0.short?.remaining}).prefix(1)) : model.orderedAgents
        HStack(spacing:0) {
            ForEach(agents,id:\.self){j in
                if j != agents.first {Divider().frame(height:height*0.6)}
                Button{tap(j)} label:{BarItem(model:model,j:j,height:height,detail:min(4,detail))}
                    .buttonStyle(.plain).accessibilityLabel(model.summary(j)).onHover{hover(j,$0)}
            }
        }.fixedSize()
    }
}
// The menu bar item: as narrow as possible, in the menu bar's own text colour unless something is low.
struct MenuStrip: View {
    @ObservedObject var model:Model
    @Environment(\.colorScheme) private var scheme
    private func number(_ s:Slot,_ size:CGFloat,quiet:Bool=false) -> some View {
        let alert=s.level == .low || s.level == .critical
        // At zero the useful number is the time until it comes back.
        return Text((s.remaining ?? 1)<=0 ? s.countdown : s.value).font(model.options.font(size,weight:.medium)).monospacedDigit().lineLimit(1).fixedSize()
            .foregroundStyle(alert ? Palette(light:scheme == .light).ink(s.level) : .primary)
            .opacity(s.stale ? 0.5 : quiet && !alert ? 0.75 : 1)
    }
    var body:some View {
        let style=model.options.widget.menuStyle ?? "stacked"
        let agents=style=="lowest" ? Array(Model.order(model.options.visibleAgents,"lowest",model.values.map{$0.short?.remaining}).prefix(1)) : model.orderedAgents
        HStack(spacing:7) {
            if model.options.barHidden || agents.isEmpty {Image(systemName:"waveform.path")}
            else {ForEach(agents,id:\.self){j in
                let short=model.slot(j)
                HStack(spacing:3) {
                    Tile(j:j,size:14)
                    if model.problem(j) {Image(systemName:"exclamationmark.circle").font(.system(size:11))}
                    else if style=="stacked" {
                        VStack(alignment:.trailing,spacing:-1) {number(short,9);number(model.slot(j,weekly:true),9,quiet:true)}
                    } else {number(short,12)}
                }
            }}
        }.padding(.horizontal,2).fixedSize().accessibilityHidden(true)
    }
}
struct Card: View {
    @ObservedObject var model:Model
    var j:Int
    @Environment(\.colorScheme) private var scheme
    private func quota(_ weekly:Bool) -> some View {
        let s=model.slot(j,weekly:weekly), w=model.options.widget, meter=weekly ? model.values[j].week : model.values[j].short
        let at=weekly ? meter.map{w.clock(Date(timeIntervalSince1970:Double($0.reset)),weekday:true)} ?? "" : s.clock
        return VStack(spacing:4) {
            HStack(alignment:.firstTextBaseline,spacing:6) {
                Text(weekly ? "Weekly" : "5-hour").foregroundStyle(.secondary)
                Text(s.value+(s.remaining==nil ? "" : " "+w.mode)).fontWeight(.semibold).monospacedDigit()
                    .foregroundStyle(s.level == .low || s.level == .critical ? Palette(light:scheme == .light).ink(s.level) : .primary)
                    .opacity(s.stale ? 0.5 : 1)
                Spacer(minLength:4)
                Text(s.remaining==nil ? s.note ?? "No reading" : "\(s.countdown) · \(at)").foregroundStyle(.secondary).monospacedDigit()
            }.font(model.options.font(12)).lineLimit(1)
            Bar(slot:s,used:w.showUsed==true,height:5)
        }.accessibilityElement(children:.combine)
    }
    var body:some View {
        let v=model.values[j], seen=max(v.short?.seen ?? 0,v.week?.seen ?? 0), (text,warn)=pace(v.short)
        let status=j==1 ? model.claudeStatus : nil
        let forecast=QuotaPace.classify(v.short) == .learning ? "Waiting for enough usage history" : text
        let line=Text(forecast).font(model.options.font(11.5)).foregroundStyle(warn ? Palette(light:scheme == .light).ink(.low) : .secondary)
            .fixedSize(horizontal:false,vertical:true)
        VStack(alignment:.leading,spacing:8) {
            HStack(spacing:8) {
                Tile(j:j,size:22)
                Text(names[j]+(profile>0 ? " · profile \(profile)" : "")).font(model.options.font(13,weight:.semibold)).lineLimit(1).layoutPriority(1)
                Spacer(minLength:4)
                Text(seen>0 ? "Updated "+ago(seen) : "No reading yet").font(model.options.font(11)).foregroundStyle(.secondary).lineLimit(1)
            }
            if let status,status.outcome != .ok {
                HStack(alignment:.firstTextBaseline) {
                    Label(status.detail+(seen>0 ? ". Last reading \(model.options.widget.clock(Date(timeIntervalSince1970:Double(seen))))" : ""),systemImage:"exclamationmark.triangle.fill")
                        .foregroundStyle(Palette(light:scheme == .light).ink(.low)).fixedSize(horizontal:false,vertical:true)
                    Spacer(minLength:4)
                    if status.outcome == .expired {Button(model.renewing ? "Renewing…" : "Renew sign-in"){model.renewClaude()}.disabled(model.renewing)}
                }.font(model.options.font(11.5))
                if status.outcome == .signedOut {Text("Open Claude Code in Terminal and sign in, then choose Refresh.").font(model.options.font(11)).foregroundStyle(.secondary)}
            }
            if warn {line}
            quota(false);quota(true)
            if !warn && v.short?.valid==true {line}
            if let latest=model.lastNotification[j] {
                Text(latest).font(model.options.font(11)).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            }
        }.padding(.horizontal,12).padding(.vertical,10)
        .background(Color.primary.opacity(0.06),in:RoundedRectangle(cornerRadius:10,style:.continuous))
    }
}
func ago(_ seen:Int) -> String { let m=max(0,timestamp()-seen)/60; return m<1 ? "just now" : m<60 ? "\(m) min ago" : WidgetPreferences.duration(m*60)+" ago" }
// Every connected provider's card, with the actions that must always be reachable.
struct Details: View {
    @ObservedObject var model:Model
    var wide=false
    // The pinned panel has a fixed height, so its cards scroll and the actions stay in view.
    var scrolls=false
    var body:some View {
        VStack(spacing:10) {
            let layout=wide ? AnyLayout(HStackLayout(alignment:.top,spacing:10)) : AnyLayout(VStackLayout(spacing:10))
            let cards=layout {ForEach(Model.order((0..<2).filter{model.options.connected($0)},model.options.widget.order=="claude" ? "claude" : "codex",[]),id:\.self){Card(model:model,j:$0)}}
            if scrolls {ScrollView {cards}.scrollIndicators(.hidden)} else {cards}
            HStack {
                Button("Refresh"){model.refreshNow()}
                Spacer()
                Button("Settings…"){openSettings()}
                Button("Quit"){NSApp.terminate(nil)}
            }.font(model.options.font(12))
        }.padding(12)
    }
}
struct Flyout: View {
    @ObservedObject var model:Model
    @State private var drag:(NSPoint,CGSize)?
    var body:some View {
        let left=model.placement != .dockLeft, corner:Alignment=left ? .topLeading : .topTrailing
        ZStack {
            Details(model:model,wide:model.flyoutSize.width>=440,scrolls:true)
            Image(systemName:"line.diagonal").font(.system(size:10,weight:.medium)).rotationEffect(.degrees(left ? 90 : 0))
                .foregroundStyle(.secondary).opacity(0.6).frame(width:16,height:16).contentShape(Rectangle()).padding(3)
                .gesture(DragGesture(minimumDistance:1,coordinateSpace:.global).onChanged{_ in
                    let m=NSEvent.mouseLocation
                    if drag==nil {drag=(m,model.flyoutSize)}
                    guard let (start,size)=drag else {return}
                    model.resizeFlyout(CGSize(width:size.width+(left ? start.x-m.x : m.x-start.x),height:size.height+m.y-start.y))
                }.onEnded{_ in drag=nil;model.resizeFlyout(model.flyoutSize,save:true)})
                .accessibilityLabel("Resize details").frame(maxWidth:.infinity,maxHeight:.infinity,alignment:corner)
        }
        .frame(width:model.flyoutSize.width,height:model.flyoutSize.height).modifier(Glass())
    }
}
struct Glass: ViewModifier {
    func body(content:Content) -> some View {
        content.background(.regularMaterial,in:RoundedRectangle(cornerRadius:14,style:.continuous))
            .overlay(RoundedRectangle(cornerRadius:14,style:.continuous).strokeBorder(Color.primary.opacity(0.14),lineWidth:0.5))
            .clipShape(RoundedRectangle(cornerRadius:14,style:.continuous))
    }
}
// The resident panel beside the Dock or floating.
struct Widget: View {
    @ObservedObject var model:Model
    @State private var hover:Int?
    @State private var generation=0
    @State private var drag:(NSPoint,CGSize)?
    @State private var moveStart:(NSPoint,NSPoint)?
    private func track(_ index:Int,_ inside:Bool) {
        generation+=1
        let current=generation
        if inside {if model.options.widget.hover {hover=index}}
        else {DispatchQueue.main.asyncAfter(deadline:.now()+0.24){if current==generation {hover=nil}}}
    }
    private func strip(_ detail:Int) -> some View {
        BarStrip(model:model,height:model.shown.height,detail:detail,tap:{_ in model.showFlyout(!model.flyout)},hover:track)
    }
    private var moveGrip:some View {
        Image(systemName:"arrow.up.and.down.and.arrow.left.and.right").font(.system(size:9))
            .foregroundStyle(.secondary).frame(width:15,height:18)
            .contentShape(Rectangle()).accessibilityLabel("Move floating widget")
            .gesture(DragGesture(minimumDistance:1,coordinateSpace:.global).onChanged{_ in
                let mouse=NSEvent.mouseLocation
                if moveStart==nil {moveStart=(mouse,panel.frame.origin)}
                guard let (start,origin)=moveStart else {return}
                model.floatingOrigin=NSPoint(x:origin.x+mouse.x-start.x,y:origin.y+mouse.y-start.y)
                place()
            }.onEnded{_ in moveStart=nil;model.floatingOrigin=panel.frame.origin;model.saveFloatingPosition()})
    }
    private var sizeGrip:some View {
        Image(systemName:"line.diagonal").font(.system(size:10,weight:.medium)).rotationEffect(.degrees(90))
            .foregroundStyle(.secondary).opacity(0.6).frame(width:16,height:16).contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance:1,coordinateSpace:.global).onChanged{_ in
                let m=NSEvent.mouseLocation
                if drag==nil {drag=(m,model.size)}
                guard let (start,size)=drag else {return}
                let height=size.height+start.y-m.y
                model.options.widget.maxHeight=min(112,max(24,Int(height)))
                model.resize(CGSize(width:size.width+m.x-start.x,height:height))
            }.onEnded{_ in drag=nil;model.save{_ in};model.resize(model.size,save:true)})
            .accessibilityLabel("Resize")
    }
    var body:some View {
        Group {
            if model.placement == .floating {
                HStack(spacing:0) {
                    if !model.options.widget.locked {moveGrip}
                    ViewThatFits(in:.horizontal) {ForEach(0..<BarStrip.details,id:\.self){strip($0)}}
                        .frame(maxWidth:.infinity,alignment:.leading)
                    if !model.options.widget.locked {sizeGrip}
                }
            } else {strip(model.detail)}
        }
        .frame(maxWidth:.infinity,maxHeight:.infinity).modifier(Glass())
        .popover(isPresented:Binding(get:{model.options.widget.hover && hover != nil && !model.flyout},set:{if !$0 {hover=nil}}),arrowEdge:.top){
            let agent=hover.flatMap{model.options.visibleAgents.contains($0) ? $0 : nil} ?? model.options.visibleAgents.first ?? 0
            Card(model:model,j:agent).frame(width:model.options.fontScale>110 ? 380 : 340).padding(8).onHover{track(agent,$0)}
        }
        .onChange(of:model.options.widget.hover){enabled in if !enabled {generation+=1;hover=nil}}
    }
}

// One menu for every placement, native so it also opens from the menu bar item.
final class ActionItem: NSMenuItem {
    private var run:()->Void={}
    convenience init(_ title:String,on:Bool=false,_ run:@escaping ()->Void) {
        self.init(title:title,action:#selector(fire),keyEquivalent:"")
        self.run=run;target=self;state=on ? .on : .off
    }
    @objc private func fire() {run()}
}
func appMenu() -> NSMenu {
    let menu=NSMenu(), position=NSMenu()
    menu.addItem(ActionItem("Refresh"){model.refreshNow()})
    if model.placement != .menuBar {
        menu.addItem(ActionItem(model.flyout ? "Hide details" : "Show details"){model.showFlyout(!model.flyout)})
        menu.addItem(ActionItem(model.options.barHidden ? "Show bar" : "Hide bar"){model.save{$0.barHidden.toggle()};place()})
    }
    for p in Placement.allCases {position.addItem(ActionItem(p.rawValue,on:model.placement==p){setPlacement(p)})}
    let item=NSMenuItem(title:"Position",action:nil,keyEquivalent:"")
    item.submenu=position;menu.addItem(item)
    menu.addItem(.separator())
    menu.addItem(ActionItem("Settings…"){openSettings()})
    if let m=model.available {
        menu.addItem(ActionItem("Install update \(m.version)…"){model.installUpdate()})
        menu.addItem(ActionItem("Skip this version"){model.skipUpdate()})
    } else {menu.addItem(ActionItem("Check for updates"){model.checkUpdates(manual:true);openSettings(tab:.updates)})}
    menu.addItem(.separator())
    menu.addItem(ActionItem("Quit AgentPulse"){NSApp.terminate(nil)})
    return menu
}
// Lets the status bar button receive the clicks; the hosted view only draws.
final class PassiveHost<V:View>: NSHostingView<V> {
    override func hitTest(_ point:NSPoint) -> NSView? {nil}
}
final class MenuBarItem: NSObject, NSPopoverDelegate {
    let item=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
    private let view=PassiveHost(rootView:MenuStrip(model:model))
    private let popover=NSPopover()
    override init() {
        super.init()
        guard let button=item.button else {return}
        button.addSubview(view)
        button.target=self;button.action=#selector(click)
        button.sendAction(on:[.leftMouseUp,.rightMouseUp])
        let content=NSHostingController(rootView:Details(model:model).frame(width:350))
        content.sizingOptions=[.preferredContentSize]
        popover.contentViewController=content
        popover.behavior = .transient
    }
    func fit() {
        let size=view.fittingSize
        if item.length != size.width {item.length=size.width}
        view.frame=NSRect(x:0,y:((item.button?.bounds.height ?? 24)-size.height)/2,width:size.width,height:size.height)
        item.button?.setAccessibilityLabel("AgentPulse. "+model.options.visibleAgents.map(model.summary).joined(separator:". "))
    }
    func close() {popover.performClose(nil)}
    @objc private func click() {
        guard let button=item.button else {return}
        let event=NSApp.currentEvent
        if event?.type == .rightMouseUp || event?.modifierFlags.contains(.control)==true {
            close()
            appMenu().popUp(positioning:nil,at:NSPoint(x:0,y:button.bounds.maxY+6),in:button)
        } else if popover.isShown {close()}
        else {
            NSApp.activate(ignoringOtherApps:true)
            popover.show(relativeTo:button.bounds,of:button,preferredEdge:.minY)
        }
    }
}
