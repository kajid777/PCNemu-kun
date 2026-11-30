import Foundation

enum NemuError: LocalizedError {
    case invalid(String)
    var errorDescription: String? { if case .invalid(let message) = self { return message }; return nil }
}

struct BlockedRange: Codable, Equatable {
    var start: Int
    var end: Int
}

struct DayRule: Codable, Equatable {
    // Calendar weekday: Sunday = 1, Monday = 2, Saturday = 7.
    var weekday: Int
    var enabled = true
    var ranges: [BlockedRange]
}

struct Settings: Codable, Equatable {
    var resetMinute = 240
    var idleMinutes = 5
    var warnings = [30, 10, 1]
    var testMode = true
    var autoStart = false
    var language = "ja"
}

struct SavedState: Codable, Equatable {
    var schema = 1
    var settings = Settings()
    var days: [DayRule] = (1...7).map { day in
        DayRule(weekday: day, ranges: [BlockedRange(
            start: day == 6 ? 90 : (day == 1 || day == 7 ? 120 : 30),
            end: day == 1 || day == 7 ? 480 : 420)])
    }
    var usage: [String: Double] = [:]
    var bypassDays: Set<String> = []

    func validate() throws {
        guard schema == 1, (0..<1440).contains(settings.resetMinute),
              (1...120).contains(settings.idleMinutes),
              (1...10).contains(settings.warnings.count),
              settings.warnings.allSatisfy({ (1...1440).contains($0) }),
              Set(settings.warnings).count == settings.warnings.count,
              ["ja", "en", "zh"].contains(settings.language),
              days.count == 7, Set(days.map(\.weekday)) == Set(1...7),
              days.flatMap(\.ranges).allSatisfy({
                  (0..<1440).contains($0.start) && (0..<1440).contains($0.end) && $0.start != $0.end
              }), usage.values.allSatisfy({ $0.isFinite && $0 >= 0 }) else {
            throw NemuError.invalid("Invalid saved settings. The existing file has been left unchanged.")
        }
    }
}

final class StateStore {
    let url: URL
    init(url: URL) { self.url = url }
    func load() throws -> SavedState {
        guard FileManager.default.fileExists(atPath: url.path) else { return SavedState() }
        let state = try JSONDecoder().decode(SavedState.self, from: Data(contentsOf: url))
        try state.validate()
        return state
    }
    func save(_ state: SavedState) throws {
        try state.validate()
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(state).write(to: url, options: .atomic)
    }
}

enum Rules {
    static func minute(_ text: String) throws -> Int {
        guard text.range(of: "^[0-9]{1,2}:[0-9]{2}$", options: .regularExpression) != nil else {
            throw NemuError.invalid("HH:mm")
        }
        let parts = text.split(separator: ":").compactMap { Int($0) }
        guard parts.count == 2, parts[0] < 24, parts[1] < 60 else { throw NemuError.invalid("HH:mm") }
        return parts[0] * 60 + parts[1]
    }
    static func time(_ minute: Int) -> String { String(format: "%02d:%02d", minute / 60, minute % 60) }
    static func parseRanges(_ text: String) throws -> [BlockedRange] {
        try text.split(separator: ";").filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }.map { part in
            let ends = part.split(separator: "-", omittingEmptySubsequences: false)
            guard ends.count == 2 else { throw NemuError.invalid("HH:mm-HH:mm; HH:mm-HH:mm") }
            let start = try minute(ends[0].trimmingCharacters(in: .whitespaces))
            let end = try minute(ends[1].trimmingCharacters(in: .whitespaces))
            guard start != end else { throw NemuError.invalid("Start and end must differ.") }
            return BlockedRange(start: start, end: end)
        }
    }
    static func rangesText(_ ranges: [BlockedRange]) -> String {
        ranges.map { "\(time($0.start))-\(time($0.end))" }.joined(separator: "; ")
    }
    static func warningMinutes(_ text: String) throws -> [Int] {
        let parts = text.split(separator: ",", omittingEmptySubsequences: false)
        let values = parts.compactMap { Int($0.trimmingCharacters(in: .whitespaces)) }
        guard values.count == parts.count, (1...10).contains(values.count),
              values.allSatisfy({ (1...1440).contains($0) }), Set(values).count == values.count else {
            throw NemuError.invalid("1–1440; e.g. 30,10,1")
        }
        return values
    }
    static func usageDay(_ now: Date, reset: Int, calendar: Calendar = .current) -> String {
        let start = calendar.startOfDay(for: now)
        let boundary = calendar.date(bySettingHour: reset / 60, minute: reset % 60, second: 0, of: start)!
        let day = now < boundary ? calendar.date(byAdding: .day, value: -1, to: start)! : start
        let c = calendar.dateComponents([.year, .month, .day], from: day)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }
    static func isBlocked(_ now: Date, days: [DayRule], calendar: Calendar = .current) -> Bool {
        let weekday = calendar.component(.weekday, from: now)
        guard let today = days.first(where: { $0.weekday == weekday }), today.enabled else { return false }
        let minute = calendar.component(.hour, from: now) * 60 + calendar.component(.minute, from: now)
        if today.ranges.contains(where: { $0.start < $0.end
            ? minute >= $0.start && minute < $0.end : minute >= $0.start }) { return true }
        let previous = weekday == 1 ? 7 : weekday - 1
        return days.first(where: { $0.weekday == previous && $0.enabled })?.ranges.contains(where: {
            $0.start > $0.end && minute < $0.end
        }) ?? false
    }
    static func nextStart(_ now: Date, days: [DayRule], calendar: Calendar = .current) -> Date? {
        var best: Date?
        for offset in 0...7 {
            let date = calendar.date(byAdding: .day, value: offset, to: calendar.startOfDay(for: now))!
            let weekday = calendar.component(.weekday, from: date)
            guard let rule = days.first(where: { $0.weekday == weekday && $0.enabled }) else { continue }
            for range in rule.ranges {
                guard let start = calendar.date(bySettingHour: range.start / 60, minute: range.start % 60,
                                                second: 0, of: date), start > now else { continue }
                if best == nil || start < best! { best = start }
            }
        }
        return best
    }
}

enum MonitorEffect: Equatable {
    case warning(Int, Date)
    case grace(Int)
    case testLock
    case lock
}

final class Monitor {
    var state: SavedState
    let calendar: Calendar
    private(set) var day: String
    private(set) var blocked = false
    private(set) var graceRemaining: Double?
    private var lastTime: Double?
    private var handled = false
    private var shown: Set<String> = []
    init(state: SavedState, now: Date, calendar: Calendar = .current) {
        self.state = state
        self.calendar = calendar
        day = Rules.usageDay(now, reset: state.settings.resetMinute, calendar: calendar)
    }
    var used: Double { state.usage[day, default: 0] }
    var bypassed: Bool { state.bypassDays.contains(day) }
    func resetTiming() { lastTime = nil; graceRemaining = nil; handled = false }
    func configurationSaved(now: Date) {
        day = Rules.usageDay(now, reset: state.settings.resetMinute, calendar: calendar)
        shown.removeAll()
        resetTiming()
    }
    func pauseToday() { state.bypassDays.insert(day); resetTiming() }

    // Monotonic time avoids counting clock changes or suspension as active use.
    func tick(now: Date, uptime: Double, idleSeconds: Double, sessionActive: Bool) -> [MonitorEffect] {
        let elapsed = lastTime.map { uptime - $0 } ?? 0
        lastTime = uptime
        let currentDay = Rules.usageDay(now, reset: state.settings.resetMinute, calendar: calendar)
        let dayChanged = day != currentDay
        if dayChanged {
            day = currentDay
            shown.removeAll()
            graceRemaining = nil
            handled = false
        }
        let consecutive = elapsed >= 0 && elapsed <= 3
        if !dayChanged && consecutive && sessionActive && idleSeconds < Double(state.settings.idleMinutes * 60) {
            state.usage[day, default: 0] += elapsed
        }
        let wasBlocked = blocked
        blocked = Rules.isBlocked(now, days: state.days, calendar: calendar) && !bypassed
        if wasBlocked != blocked || !sessionActive || !consecutive {
            graceRemaining = nil
            handled = false
        }
        guard sessionActive else { return [] }
        if blocked {
            guard !handled else { return [] }
            if let remaining = graceRemaining {
                graceRemaining = max(0, remaining - (consecutive ? elapsed : 0))
            } else { graceRemaining = 60 }
            if graceRemaining! <= 0 {
                handled = true
                graceRemaining = nil
                return [state.settings.testMode ? .testLock : .lock]
            }
            return [.grace(Int(ceil(graceRemaining!)))]
        }
        graceRemaining = nil
        guard !bypassed, let next = Rules.nextStart(now, days: state.days, calendar: calendar) else { return [] }
        let seconds = next.timeIntervalSince(now)
        guard let threshold = state.settings.warnings.filter({ seconds <= Double($0 * 60) }).min() else { return [] }
        let key = "\(day)|\(next.timeIntervalSince1970)|\(threshold)"
        guard !shown.contains(key) else { return [] }
        for t in state.settings.warnings where t >= threshold {
            shown.insert("\(day)|\(next.timeIntervalSince1970)|\(t)")
        }
        return [.warning(threshold, next)]
    }
}
