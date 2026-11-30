import Foundation

var checks = 0
func check(_ value: @autoclosure () throws -> Bool, _ message: String) {
    checks += 1
    do { if try value() { return } } catch { fputs("\(error)\n", stderr) }
    fputs("FAIL: \(message)\n", stderr); exit(1)
}
func rejects(_ message: String, _ body: () throws -> Void) {
    do { try body(); check(false, message) } catch { check(true, message) }
}
var calendar = Calendar(identifier: .gregorian)
calendar.timeZone = TimeZone(identifier: "Asia/Tokyo")!
func date(_ text: String) -> Date {
    let f = DateFormatter(); f.calendar = calendar; f.timeZone = calendar.timeZone
    f.dateFormat = "yyyy-MM-dd HH:mm:ss"; return f.date(from: text)!
}
func emptyState() -> SavedState {
    var s = SavedState(); s.days = (1...7).map { DayRule(weekday: $0, ranges: []) }; return s
}
check(try Rules.minute("5:09") == 309, "one digit hour")
check(try Rules.minute("23:59") == 1439, "last minute")
for text in ["24:00", "-1:00", "1:1", "00:60", "1:00x", ""] {
    rejects("reject time \(text)") { _ = try Rules.minute(text) }
}
check(try Rules.parseRanges("21:30-05:00; 12:00-13:00").count == 2, "multiple ranges")
check(try Rules.parseRanges(" ").isEmpty, "empty ranges")
for text in ["5:00-5:00", "5:00-", "21:00/05:00", "25:00-05:00"] {
    rejects("reject range \(text)") { _ = try Rules.parseRanges(text) }
}
check(try Rules.warningMinutes("30, 10,1") == [30, 10, 1], "warnings parse")
for text in ["", "1,1", "-1", "1441", "10,", "a"] {
    rejects("reject warnings \(text)") { _ = try Rules.warningMinutes(text) }
}
var state = emptyState()
state.days[1].ranges = [BlockedRange(start: 21 * 60, end: 5 * 60)] // Monday
check(Rules.isBlocked(date("2026-11-30 21:00:00"), days: state.days, calendar: calendar), "start inclusive")
check(!Rules.isBlocked(date("2026-11-30 20:59:59"), days: state.days, calendar: calendar), "before start")
check(Rules.isBlocked(date("2026-12-01 04:59:59"), days: state.days, calendar: calendar), "overnight carry")
check(!Rules.isBlocked(date("2026-12-01 05:00:00"), days: state.days, calendar: calendar), "end exclusive")
state.days[2].enabled = false
check(!Rules.isBlocked(date("2026-12-01 04:00:00"), days: state.days, calendar: calendar), "disabled day permits use")
state.days[2].enabled = true
check(Rules.nextStart(date("2026-11-30 21:00:00"), days: state.days, calendar: calendar) == date("2026-12-07 21:00:00"), "next week")
check(Rules.usageDay(date("2026-12-01 03:59:59"), reset: 240, calendar: calendar) == "2026-11-30", "before rollover")
check(Rules.usageDay(date("2026-12-01 04:00:00"), reset: 240, calendar: calendar) == "2026-12-01", "rollover boundary")
var dst = Calendar(identifier: .gregorian); dst.timeZone = TimeZone(identifier: "America/Los_Angeles")!
let dstDate = ISO8601DateFormatter().date(from: "2026-11-01T11:30:00Z")!
check(Rules.usageDay(dstDate, reset: 240, calendar: dst) == "2026-10-31", "DST uses wall clock rollover")

let now = date("2026-11-30 21:00:00")
let m = Monitor(state: state, now: now, calendar: calendar)
check(m.tick(now: now, uptime: 0, idleSeconds: 0, sessionActive: true) == [.grace(60)], "full initial grace")
for second in 1..<60 {
    check(m.tick(now: now.addingTimeInterval(Double(second)), uptime: Double(second), idleSeconds: 0, sessionActive: true) == [.grace(60-second)], "grace \(second)")
}
check(m.tick(now: now.addingTimeInterval(60), uptime: 60, idleSeconds: 0, sessionActive: true) == [.testLock], "test does not lock")
check(m.used == 60, "usage accumulation")
check(m.tick(now: now.addingTimeInterval(61), uptime: 61, idleSeconds: 0, sessionActive: true).isEmpty, "no repeated lock")
m.resetTiming()
check(m.tick(now: now.addingTimeInterval(600), uptime: 600, idleSeconds: 0, sessionActive: true) == [.grace(60)], "wake restarts grace")
check(m.used == 61, "sleep excluded")
_ = m.tick(now: now.addingTimeInterval(601), uptime: 601, idleSeconds: 999, sessionActive: true)
check(m.used == 61, "idle excluded")
_ = m.tick(now: now.addingTimeInterval(602), uptime: 602, idleSeconds: 0, sessionActive: false)
check(m.used == 61 && m.graceRemaining == nil, "locked excluded, grace dismissed")
m.pauseToday()
check(m.tick(now: now.addingTimeInterval(603), uptime: 603, idleSeconds: 0, sessionActive: true).isEmpty && !m.blocked, "pause today")
let loaded = Monitor(state: m.state, now: now, calendar: calendar)
check(loaded.bypassed, "bypass survives restart")
_ = loaded.tick(now: date("2026-12-01 04:00:00"), uptime: 800, idleSeconds: 0, sessionActive: true)
check(!loaded.bypassed && loaded.used == 0, "rollover resets pause and usage")
var realState = state; realState.settings.testMode = false
let real = Monitor(state: realState, now: now, calendar: calendar)
_ = real.tick(now: now, uptime: 0, idleSeconds: 0, sessionActive: true)
var effects: [MonitorEffect] = []
for second in 1...60 { effects = real.tick(now: now.addingTimeInterval(Double(second)), uptime: Double(second), idleSeconds: 0, sessionActive: true) }
check(effects == [.lock], "real lock effect after grace")

let warning = Monitor(state: state, now: now.addingTimeInterval(-1800), calendar: calendar)
check(warning.tick(now: now.addingTimeInterval(-1800), uptime: 0, idleSeconds: 0, sessionActive: true) == [.warning(30, now)], "30 minute warning")
check(warning.tick(now: now.addingTimeInterval(-1799), uptime: 1, idleSeconds: 0, sessionActive: true).isEmpty, "warning deduplicated")
check(warning.tick(now: now.addingTimeInterval(-600), uptime: 2, idleSeconds: 0, sessionActive: true) == [.warning(10, now)], "10 minute warning")
var twice = state; twice.days[1].ranges.append(BlockedRange(start: 22*60, end: 23*60))
let two = Monitor(state: twice, now: now.addingTimeInterval(-60), calendar: calendar)
_ = two.tick(now: now.addingTimeInterval(-60), uptime: 0, idleSeconds: 0, sessionActive: true)
check(two.tick(now: now.addingTimeInterval(3540), uptime: 1, idleSeconds: 0, sessionActive: true) == [.grace(60)], "overlapping range remains blocked")
var split = emptyState(); split.days[1].ranges = [BlockedRange(start: 12*60, end: 13*60), BlockedRange(start: 15*60, end: 16*60)]
let separate = Monitor(state: split, now: date("2026-11-30 11:59:00"), calendar: calendar)
check(separate.tick(now: date("2026-11-30 11:59:00"), uptime: 0, idleSeconds: 0, sessionActive: true).count == 1, "first range warning")
check(separate.tick(now: date("2026-11-30 14:59:00"), uptime: 1, idleSeconds: 0, sessionActive: true).count == 1, "second range warning not suppressed")

let temporary = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
defer { try? FileManager.default.removeItem(at: temporary) }
let store = StateStore(url: temporary.appendingPathComponent("state.json"))
check(try store.load() == SavedState(), "new state defaults")
try store.save(m.state)
check(try store.load() == m.state, "atomic persistence round trip")
let corrupt = Data("broken".utf8); try corrupt.write(to: store.url)
rejects("corrupt file fails visibly") { _ = try store.load() }
check(try Data(contentsOf: store.url) == corrupt, "corrupt data not replaced")
var invalid = state; invalid.settings.idleMinutes = 0
rejects("invalid saved configuration rejected") { try store.save(invalid) }
print("Passed \(checks) core checks; no OS locking, login item registration, or user data changes.")
