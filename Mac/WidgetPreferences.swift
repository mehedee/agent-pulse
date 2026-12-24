import Foundation
import SwiftUI

struct WidgetPreferences: Codable, Equatable {
    // 0.7 layout. Optional, so files saved by older versions still load.
    var layout:String?,lineBars:String?,menuStyle:String?,order:String?
    // Used by 0.7: maxHeight, clock12, names, hideLogo, weekly, countdown, indicator, hover, locked, topmost, fill, theme, showUsed.
    // The rest is kept only so that going back to 0.6 restores the old look.
    var maxRows = 2, maxHeight = 40
    var clock12 = false, bold = false, crisp = true, tabular = true
    var names = false, hideLogo = false, rings = true, weeklyRing = true
    var weekly = true, countdown = true, indicator = true, hover = true, locked = false, topmost = true
    var fill = "off", fillUsesAlert = false, fillThreshold = 20, fillColor = 0xFFC078
    var tint = "off", priority = "allowance", theme = "system"
    var layoutVersion:Int?,topPadding:Int?,bottomPadding:Int?,shortThickness:Int?,weeklyThickness:Int?
    var showUsed:Bool?,shortTrack:Bool?,weeklyTrack:Bool?
    var layoutRows:[[String]]?,customText:String?,separator:String?
    static let fields=["quota","short","weekly","reset","weekly-reset","name","icon","pace","warning","separator","custom"]

    mutating func fix() {
        if layout != "headline" {layout="window"}
        if lineBars != "edge" {lineBars="inline"}
        if !["five","lowest"].contains(menuStyle) {menuStyle="stacked"}
        if !["claude","lowest"].contains(order) {order="codex"}
        maxRows = min(4,max(1,maxRows))
        maxHeight = min(112,max(24,maxHeight))
        fillThreshold = min(99,max(1,fillThreshold))
        if !["off","pulse","steady"].contains(fill) {fill = "off"}
        if !(0...0xFFFFFF).contains(fillColor) {fillColor = 0xFFC078}
        if !["off","allowance","all"].contains(tint) {tint = "off"}
        if !["allowance","reset","warnings"].contains(priority) {priority = "allowance"}
        if !["light","dark"].contains(theme) {theme = "system"}
        topPadding=min(16,max(0,topPadding ?? 1));bottomPadding=min(16,max(0,bottomPadding ?? 1))
        shortThickness=min(8,max(1,shortThickness ?? 2));weeklyThickness=min(8,max(1,weeklyThickness ?? 2))
        if layoutVersion != nil && layoutVersion != 1 {layoutRows=nil}
        layoutVersion=1
        layoutRows=layoutRows.map { rows in Array(rows.prefix(4)).map { row in
            var seen=Set<String>()
            return row.filter{Self.fields.contains($0) && seen.insert($0).inserted}
        }}
        customText=Self.clean(customText ?? "",limit:40);separator=Self.clean(separator ?? "|",limit:4)
    }

    static func clean(_ value:String,limit:Int) -> String {
        String(value.filter{!$0.unicodeScalars.contains(where:CharacterSet.controlCharacters.contains)}.prefix(limit))
    }
    var mode:String {showUsed == true ? "used" : "left"}
    func amount(_ remaining:Double) -> Double {
        let value=min(100,max(0,remaining))
        return showUsed == true ? 100-value : value
    }
    func percent(_ remaining:Double?) -> String {
        guard let remaining else {return "—"}
        let value=amount(remaining)
        return value>0 && value<1 ? "<1%" : "\(Int(value))%"
    }
    static func duration(_ seconds:Int) -> String {
        let m=max(0,seconds)/60,h=m/60,d=h/24
        return d>0 ? "\(d)d \(h%24)h" : h>0 ? "\(h)h \(m%60)m" : m>0 ? "\(m)m" : "<1m"
    }

    func clock(_ date: Date,weekday: Bool = false,timeZone: TimeZone = .current) -> String {
        let format = DateFormatter()
        format.locale = Locale(identifier:"en_US_POSIX")
        format.timeZone = timeZone
        format.dateFormat = (weekday ? "EEE " : "") + (clock12 ? "h:mm a" : "HH:mm")
        return format.string(from:date)
    }

}

struct QuotaFill: View {
    var enabled: Bool
    var pulse: Bool
    var color: Color
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var bright = false

    var body: some View {
        RoundedRectangle(cornerRadius:5).fill(color.opacity(enabled ? (bright && !reduceMotion ? 0.22 : 0.12) : 0))
            .allowsHitTesting(false)
            .task(id:enabled && pulse && !reduceMotion) {
                bright = false
                guard enabled && pulse && !reduceMotion else {return}
                for _ in 0..<3 {
                    withAnimation(.easeInOut(duration:0.6)) {bright = true}
                    try? await Task.sleep(nanoseconds:600_000_000)
                    guard !Task.isCancelled else {return}
                    withAnimation(.easeInOut(duration:0.6)) {bright = false}
                    try? await Task.sleep(nanoseconds:600_000_000)
                    guard !Task.isCancelled else {return}
                }
            }
    }
}
