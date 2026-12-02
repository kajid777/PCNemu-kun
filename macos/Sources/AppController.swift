import AppKit
import ApplicationServices
import ServiceManagement

final class AppController: NSObject, NSApplicationDelegate, NSWindowDelegate {
    let smokeDirectory: URL?
    let store: StateStore
    let monitor: Monitor
    var window: NemuWindow!
    var surface: ArtSurface!
    var pages: [PanelSurface] = []
    var status: NSTextField!
    var usage: NSTextField!
    var remaining: NSTextField!
    var ranges: [NSTextField] = []
    var checks: [ArtCheck] = []
    var resetField: NSTextField!
    var idleField: NSTextField!
    var warningField: NSTextField!
    var testCheck: ArtCheck!
    var startupCheck: ArtCheck!
    var statusItem: NSStatusItem!
    var timer: Timer?
    var lastSave = ProcessInfo.processInfo.systemUptime
    var suspended = false
    var sessionLocked = false
    var monitoringFailed = false
    var modal = false
    var gracePanel: NSPanel?
    var graceLabel: NSTextField?
    var warningPanel: NSPanel?
    var clickSound: NSSound?
    var selectedPage = 0

    init(smokeDirectory: URL?) throws {
        self.smokeDirectory = smokeDirectory
        let base = smokeDirectory ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("PCNemu-kun")
        store = StateStore(url: base.appendingPathComponent("state.json"))
        monitor = Monitor(state: try store.load(), now: Date())
        super.init()
    }
    func t(_ ja: String, _ en: String, _ zh: String) -> String {
        switch monitor.state.settings.language { case "en": return en; case "zh": return zh; default: return ja }
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        if smokeDirectory != nil { fputs("AppKit did finish launching\n", stderr) }
        buildWindow()
        if smokeDirectory != nil { fputs("Window constructed\n", stderr) }
        buildMenu()
        applyLanguage()
        clickSound = NSSound(contentsOf: Artwork.resourceURL.appendingPathComponent("ButtonClick.wav"), byReference: false)
        if let smokeDirectory {
            DispatchQueue.main.async { self.smokeTest(output: smokeDirectory) }
            return
        }
        let workspace = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.screensDidSleepNotification, NSWorkspace.sessionDidResignActiveNotification] {
            workspace.addObserver(self, selector: #selector(sleeping(_:)), name: name, object: nil)
        }
        for name in [NSWorkspace.didWakeNotification, NSWorkspace.screensDidWakeNotification, NSWorkspace.sessionDidBecomeActiveNotification] {
            workspace.addObserver(self, selector: #selector(waking(_:)), name: name, object: nil)
        }
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(locked(_:)), name: NSNotification.Name("com.apple.screenIsLocked"), object: nil)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(unlocked(_:)), name: NSNotification.Name("com.apple.screenIsUnlocked"), object: nil)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(openWindow(_:)), name: NSNotification.Name("com.kajid777.pcnemukun.show"), object: nil)
        timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(timer!, forMode: .common)
        openWindow(nil)
    }
    func sound() { clickSound?.stop(); clickSound?.play() }
    func buildWindow() {
        let available = NSScreen.main?.visibleFrame.size ?? NSSize(width: 1440, height: 900)
        let scale = min(0.9, (available.width - 40) / 1200, (available.height - 40) / 1050)
        let size = NSSize(width: 1200 * scale, height: 1050 * scale)
        window = NemuWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .miniaturizable], backing: .buffered, defer: false)
        window.title = "PCNemu-kun"; window.delegate = self
        window.isOpaque = false; window.backgroundColor = .clear; window.hasShadow = false
        window.isReleasedWhenClosed = false
        surface = ArtSurface(frame: NSRect(origin: .zero, size: size))
        window.contentView = surface
        surface.bounds = NSRect(x: 0, y: 0, width: 1200, height: 1050)
        pages = [PanelSurface(name: "HomeScreen.png"), PanelSurface(name: "ScheduleScreen.png"), PanelSurface(name: "SettingScreenJaFlags.png")]
        for page in pages { surface.addSubview(page) }
        status = label(x: 78, y: 106, width: 220, height: 32, size: 24)
        usage = label(x: 78, y: 208, width: 225, height: 31, size: 24)
        remaining = label(x: 344, y: 208, width: 190, height: 31, size: 24)
        for label in [status!, usage!, remaining!] { pages[0].addSubview(label) }
        addButton(page: 0, rect: NSRect(x: 125, y: 291, width: 91, height: 64), label: "Pause today") { self.pauseToday() }
        addButton(page: 0, rect: NSRect(x: 338, y: 291, width: 91, height: 64), label: "Quit") { self.quit(nil) }
        addButton(page: 1, rect: NSRect(x: 231, y: 47, width: 92, height: 64), label: "Save schedule") { self.saveSettings() }
        let weekdays = [2, 3, 4, 5, 6, 7, 1]
        for (row, weekday) in weekdays.enumerated() {
            let day = monitor.state.days.first { $0.weekday == weekday }!
            let check = ArtCheck(x: 244, y: CGFloat(175 + row * 26), width: 90, label: "Weekday \(weekday)", checked: day.enabled) { self.sound() }
            checks.append(check); pages[1].addSubview(check)
            ranges.append(input(page: 1, x: 344, y: CGFloat(168 + row * 26), width: 129, height: 17, text: Rules.rangesText(day.ranges), label: "Blocked hours \(weekday)"))
        }
        let settings = monitor.state.settings
        resetField = input(page: 2, x: 87, y: 89, width: 89, height: 21, text: Rules.time(settings.resetMinute), label: "Day rollover HH:mm")
        idleField = input(page: 2, x: 87, y: 141, width: 89, height: 21, text: String(settings.idleMinutes), label: "Idle minutes")
        warningField = input(page: 2, x: 87, y: 193, width: 133, height: 21, text: settings.warnings.map(String.init).joined(separator: ","), label: "Warning minutes")
        testCheck = ArtCheck(x: 83, y: 225, width: 290, label: "Test mode", checked: settings.testMode) { self.sound() }
        startupCheck = ArtCheck(x: 83, y: 247, width: 290, label: "Open at login", checked: settings.autoStart) { self.sound() }
        pages[2].addSubview(testCheck); pages[2].addSubview(startupCheck)
        addButton(page: 2, rect: NSRect(x: 90, y: 276, width: 91, height: 64), label: "Save settings") { self.saveSettings() }
        for (language, y) in [("ja", 60), ("zh", 138), ("en", 215)] {
            addButton(page: 2, rect: NSRect(x: 404, y: CGFloat(y), width: 91, height: 64), label: language) { self.changeLanguage(language) }
        }
        let outlines = Artwork.outlines()
        let actions: [(String, () -> Void)] = [
            ("Setting", { self.selectPage(2) }), ("Home", { self.selectPage(0) }),
            ("Schedule", { self.selectPage(1) }), ("Minimize", { self.sound(); self.window.miniaturize(nil) }),
            ("Close", { self.sound(); self.window.orderOut(nil) })]
        for (name, action) in actions {
            surface.addSubview(ArtButton(frame: surface.bounds, label: name, outline: outlines[name]!, action: action))
        }
        selectPage(0, playSound: false)
        window.center()
    }
    func label(x: CGFloat, y: CGFloat, width: CGFloat, height: CGFloat, size: CGFloat) -> NSTextField {
        let field = NSTextField(labelWithString: "")
        field.frame = NSRect(x: x, y: y, width: width, height: height)
        field.font = Artwork.valueFont(size, language: monitor.state.settings.language)
        field.textColor = .white; field.lineBreakMode = .byTruncatingTail
        field.cell?.usesSingleLineMode = true
        return field
    }
    func input(page: Int, x: CGFloat, y: CGFloat, width: CGFloat, height: CGFloat, text: String, label: String) -> NSTextField {
        let field = NSTextField(frame: NSRect(x: x, y: y, width: width, height: height))
        field.stringValue = text; field.isBezeled = false; field.drawsBackground = false
        field.textColor = NSColor(calibratedRed: 0.32, green: 0.38, blue: 0.48, alpha: 1)
        field.font = Artwork.valueFont(14, language: monitor.state.settings.language)
        field.focusRingType = .none; field.cell?.isScrollable = true
        field.setAccessibilityLabel(label)
        pages[page].addSubview(field)
        return field
    }
    func addButton(page: Int, rect: NSRect, label: String, action: @escaping () -> Void) {
        pages[page].addSubview(ArtButton(frame: rect, label: label, action: action))
    }
    func selectPage(_ index: Int, playSound: Bool = true) {
        if playSound { sound() }
        window.makeFirstResponder(nil)
        selectedPage = index
        for i in pages.indices { pages[i].isHidden = i != index }
    }
    func applyLanguage() {
        let language = monitor.state.settings.language
        let suffix = language == "en" ? "En" : (language == "zh" ? "Zh" : "")
        pages[0].image = Artwork.image("HomeScreen\(suffix).png")
        pages[1].image = Artwork.image("ScheduleScreen\(suffix).png")
        pages[2].image = Artwork.image(suffix.isEmpty ? "SettingScreenJaFlags.png" : "SettingScreen\(suffix).png")
        let loginLabel = t("Macへのログイン時に自動起動する", "Start automatically when logging in to Mac", "登录 Mac 时自动启动")
        pages[2].loginLabel = loginLabel
        startupCheck.setAccessibilityLabel(loginLabel)
        for field in [status!, usage!, remaining!] { field.font = Artwork.valueFont(24, language: language) }
        for field in ranges + [resetField!, idleField!, warningField!] { field.font = Artwork.valueFont(14, language: language) }
        if statusItem != nil { populateStatusMenu() }
        refresh()
    }
    func changeLanguage(_ language: String) {
        sound()
        window.makeFirstResponder(nil)
        var candidate = monitor.state; candidate.settings.language = language
        do { try store.save(candidate); monitor.state = candidate; applyLanguage() }
        catch { showError(error) }
    }
    func buildMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem(); main.addItem(appItem)
        let appMenu = NSMenu(title: "PCNemu-kun"); appItem.submenu = appMenu
        let open = NSMenuItem(title: "PCNemu-kun", action: #selector(openWindow(_:)), keyEquivalent: "0"); open.target = self
        appMenu.addItem(open)
        for (title, key, selector) in [("HOME", "1", #selector(home(_:))), ("SCHEDULE", "2", #selector(schedule(_:))), ("SETTING", "3", #selector(settings(_:)))] {
            let item = NSMenuItem(title: title, action: selector, keyEquivalent: key); item.target = self; appMenu.addItem(item)
        }
        appMenu.addItem(.separator())
        let quit = NSMenuItem(title: "Quit PCNemu-kun", action: #selector(quit(_:)), keyEquivalent: "q"); quit.target = self; appMenu.addItem(quit)
        let editItem = NSMenuItem(); main.addItem(editItem)
        let edit = NSMenu(title: "Edit"); editItem.submenu = edit
        for (title, selector, key) in [("Undo", Selector(("undo:")), "z"), ("Cut", #selector(NSText.cut(_:)), "x"), ("Copy", #selector(NSText.copy(_:)), "c"), ("Paste", #selector(NSText.paste(_:)), "v"), ("Select All", #selector(NSText.selectAll(_:)), "a")] {
            edit.addItem(withTitle: title, action: selector, keyEquivalent: key)
        }
        NSApp.mainMenu = main
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let icon = Artwork.image("AppIcon.png"); icon.size = NSSize(width: 22, height: 22)
        statusItem.button?.image = icon; statusItem.button?.toolTip = "PCNemu-kun"
        populateStatusMenu()
    }
    func populateStatusMenu() {
        let menu = NSMenu()
        let open = NSMenuItem(title: t("開く", "Open", "打开"), action: #selector(openWindow(_:)), keyEquivalent: ""); open.target = self
        let quit = NSMenuItem(title: t("終了", "Quit", "退出"), action: #selector(quit(_:)), keyEquivalent: ""); quit.target = self
        menu.addItem(open); menu.addItem(.separator()); menu.addItem(quit)
        statusItem.menu = menu
    }
    @objc func home(_ sender: Any?) { openWindow(nil); selectPage(0) }
    @objc func schedule(_ sender: Any?) { openWindow(nil); selectPage(1) }
    @objc func settings(_ sender: Any?) { openWindow(nil); selectPage(2) }
    @objc func openWindow(_ sender: Any?) {
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true)
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { openWindow(nil); return true }
    func windowShouldClose(_ sender: NSWindow) -> Bool { sender.orderOut(nil); return false }
    @objc func quit(_ sender: Any?) { sound(); NSApp.terminate(nil) }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        do { try store.save(monitor.state); return .terminateNow }
        catch {
            let alert = NSAlert(); alert.messageText = t("利用時間を保存できません", "Could not save usage", "无法保存使用时间")
            alert.informativeText = error.localizedDescription
            alert.addButton(withTitle: t("戻る", "Back", "返回")); alert.addButton(withTitle: t("保存せず終了", "Quit without saving", "不保存并退出"))
            return alert.runModal() == .alertSecondButtonReturn ? .terminateNow : .terminateCancel
        }
    }
    func applicationWillTerminate(_ notification: Notification) { timer?.invalidate(); closeGrace() }

    func sessionActive() -> Bool {
        let session = CGSessionCopyCurrentDictionary() as? [String: Any]
        return !suspended && !sessionLocked && (session?["CGSSessionScreenIsLocked"] as? Bool != true) && (session?[kCGSessionOnConsoleKey as String] as? Bool != false)
    }
    func idleSeconds() -> Double {
        CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: UInt32.max)!)
    }
    @objc func sleeping(_ note: Notification) { suspended = true; monitor.resetTiming(); closeGrace(); warningPanel?.close() }
    @objc func waking(_ note: Notification) { suspended = false; monitor.resetTiming() }
    @objc func locked(_ note: Notification) { sessionLocked = true; monitor.resetTiming(); closeGrace() }
    @objc func unlocked(_ note: Notification) { sessionLocked = false; monitor.resetTiming() }
    func tick() {
        guard !monitoringFailed, !modal else { return }
        let uptime = ProcessInfo.processInfo.systemUptime
        let effects = monitor.tick(now: Date(), uptime: uptime, idleSeconds: idleSeconds(), sessionActive: sessionActive())
        do {
            if uptime - lastSave >= 5 { try store.save(monitor.state); lastSave = uptime }
            // Persist first, including at the instant a real lock is requested.
            if effects.contains(.lock) { try store.save(monitor.state) }
            if monitor.graceRemaining == nil { closeGrace() }
            for effect in effects { handle(effect) }
            refresh()
        } catch { stopMonitoring(error) }
    }
    func refresh() {
        let settings = monitor.state.settings
        let minutes = Int(monitor.used) / 60
        usage.stringValue = t("\(minutes / 60)時間\(String(format: "%02d", minutes % 60))分", "\(minutes / 60)h \(String(format: "%02d", minutes % 60))m", "\(minutes / 60)小时\(String(format: "%02d", minutes % 60))分钟")
        remaining.stringValue = t("制限なし", "No limit", "无限制")
        if monitoringFailed { status.stringValue = t("監視停止中・設定保存で再開", "Stopped: save to resume", "监控停止·保存设置以恢复") }
        else if monitor.bypassed { status.stringValue = t("今日だけ解除中", "Paused today", "今日已暂停") }
        else if monitor.graceRemaining != nil { status.stringValue = t("保存猶予中", "Save your work", "请保存工作") }
        else if monitor.blocked { status.stringValue = t("使用禁止時間帯", "Blocked hours", "禁用时段") }
        else if idleSeconds() >= Double(settings.idleMinutes * 60) { status.stringValue = t("アイドル中（計測停止）", "Idle", "空闲中") }
        else { status.stringValue = t("利用中", "In use", "使用中") }
    }
    func handle(_ effect: MonitorEffect) {
        switch effect {
        case .warning(let minutes, _):
            warningPanel?.close()
            warningPanel = notice(title: t("もうすぐ終了です", "Ending soon", "即将结束"), message: t("使用禁止時間帯まで約\(minutes)分です。", "About \(minutes) minutes until blocked hours.", "距离禁用时段约\(minutes)分钟。"), grace: false)
            let shown = warningPanel
            DispatchQueue.main.asyncAfter(deadline: .now() + 20) { shown?.close() }
        case .grace(let seconds):
            if gracePanel == nil {
                warningPanel?.close()
                gracePanel = notice(title: t("そろそろ、おしまいです", "Time to stop", "即将结束"), message: "", grace: true)
            }
            graceLabel?.stringValue = t("作業を保存してください。\nあと\(seconds)秒で\(monitor.state.settings.testMode ? "ロックの模擬実行" : "Macをロック")します。", "Save your work.\n\(monitor.state.settings.testMode ? "Simulated lock" : "Mac locks") in \(seconds) seconds.", "请保存工作。\n\(seconds)秒后\(monitor.state.settings.testMode ? "模拟锁定" : "锁定 Mac")。")
        case .testLock:
            closeGrace()
            warningPanel = notice(title: "PCNemu-kun", message: t("テストモード: Macはロックしませんでした。", "Test mode: Mac was not locked.", "测试模式：Mac 未被锁定。"), grace: false)
        case .lock:
            closeGrace()
            requestLock()
        }
    }
    func closeGrace() { gracePanel?.close(); gracePanel = nil; graceLabel = nil }
    func notice(title: String, message: String, grace: Bool) -> NSPanel {
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 560, height: 260), styleMask: [.titled], backing: .buffered, defer: false)
        panel.title = title; panel.level = .floating; panel.isFloatingPanel = true
        panel.isReleasedWhenClosed = false
        let view = FlippedView(frame: NSRect(x: 0, y: 0, width: 560, height: 260))
        view.wantsLayer = true; view.layer?.backgroundColor = NSColor(calibratedRed: 0.09, green: 0.14, blue: 0.23, alpha: 1).cgColor
        let text = NSTextField(wrappingLabelWithString: message)
        text.frame = NSRect(x: 25, y: 24, width: 510, height: 140); text.textColor = .white
        text.font = Artwork.valueFont(20, language: monitor.state.settings.language); view.addSubview(text)
        let pause = NSButton(title: t("今日だけ停止", "Pause today", "暂停今天"), target: self, action: #selector(pauseFromNotice(_:)))
        pause.frame = NSRect(x: 25, y: 195, width: 170, height: 32); pause.bezelStyle = .rounded; view.addSubview(pause)
        if !grace {
            let close = NSButton(title: t("閉じる", "Close", "关闭"), target: self, action: #selector(closeNotice(_:)))
            close.frame = NSRect(x: 365, y: 195, width: 170, height: 32); close.bezelStyle = .rounded; view.addSubview(close)
        } else { graceLabel = text }
        panel.contentView = view; panel.center(); panel.orderFrontRegardless()
        return panel
    }
    @objc func closeNotice(_ sender: NSButton) { sound(); sender.window?.close() }
    @objc func pauseFromNotice(_ sender: Any?) { pauseToday() }
    func pauseToday() {
        sound()
        guard !monitor.bypassed else { return }
        modal = true
        defer { modal = false; monitor.resetTiming(); closeGrace() }
        let phrase = t("今日は制限を解除します", "Pause limits for today", "今天暂停限制")
        let alert = NSAlert(); alert.messageText = t("今日だけ停止する", "Pause for today", "仅暂停今天")
        alert.informativeText = t("次の確認文を入力してください。\n\(phrase)", "Type the following confirmation phrase.\n\(phrase)", "请输入以下确认语句。\n\(phrase)")
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 380, height: 28)); alert.accessoryView = field
        alert.addButton(withTitle: t("今日だけ解除する", "Pause today", "暂停今天")); alert.addButton(withTitle: t("戻る", "Back", "返回"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        guard field.stringValue == phrase else {
            showError(NemuError.invalid(t("確認文を正確に入力してください。", "Enter the confirmation phrase exactly.", "请准确输入确认语句。"))); return
        }
        var candidate = monitor.state; candidate.bypassDays.insert(monitor.day)
        do { try store.save(candidate); monitor.state = candidate; warningPanel?.close(); refresh() }
        catch { showError(error) }
    }
    func requestLock() {
        guard AXIsProcessTrusted() else { stopMonitoring(NemuError.invalid(accessibilityMessage())); return }
        guard let source = CGEventSource(stateID: .combinedSessionState),
              let down = CGEvent(keyboardEventSource: source, virtualKey: 12, keyDown: true),
              let up = CGEvent(keyboardEventSource: source, virtualKey: 12, keyDown: false) else {
            stopMonitoring(NemuError.invalid("Could not create the macOS Lock Screen shortcut.")); return
        }
        down.flags = [.maskCommand, .maskControl]; up.flags = [.maskCommand, .maskControl]
        down.post(tap: .cghidEventTap); up.post(tap: .cghidEventTap)
        DispatchQueue.main.asyncAfter(deadline: .now() + 5) { [weak self] in
            guard let self, !self.monitoringFailed else { return }
            let dictionary = CGSessionCopyCurrentDictionary() as? [String: Any]
            if !self.sessionLocked && dictionary?["CGSSessionScreenIsLocked"] as? Bool != true {
                self.stopMonitoring(NemuError.invalid(self.t("Macのロックを確認できませんでした。アクセシビリティ権限を確認して設定を保存してください。", "Could not confirm the Mac locked. Check Accessibility permission and save settings to resume.", "无法确认 Mac 已锁定。请检查辅助功能权限，然后保存设置。")))
            }
        }
    }
    func accessibilityMessage() -> String {
        t("ロック機能には「システム設定 → プライバシーとセキュリティ → アクセシビリティ」でPCNemu-kunを許可してください。許可後、設定をもう一度保存してください。", "Allow PCNemu-kun in System Settings → Privacy & Security → Accessibility, then save settings again to enable locking.", "请在系统设置 → 隐私与安全性 → 辅助功能中允许 PCNemu-kun，然后再次保存设置以启用锁定。")
    }
    func saveSettings() {
        sound(); window.makeFirstResponder(nil)
        do {
            var candidate = monitor.state
            do {
                candidate.settings.resetMinute = try Rules.minute(resetField.stringValue.trimmingCharacters(in: .whitespaces))
                guard let idle = Int(idleField.stringValue), (1...120).contains(idle) else { throw NemuError.invalid("Idle: 1–120") }
                candidate.settings.idleMinutes = idle
                candidate.settings.warnings = try Rules.warningMinutes(warningField.stringValue)
                let weekdays = [2, 3, 4, 5, 6, 7, 1]
                candidate.days = try weekdays.enumerated().map { row, weekday in
                    DayRule(weekday: weekday, enabled: checks[row].checked, ranges: try Rules.parseRanges(ranges[row].stringValue))
                }
            } catch {
                throw NemuError.invalid(t("入力を確認してください。時刻はHH:mm、禁止時間帯は21:30-05:00、複数は ; 区切りです。アイドルは1〜120分、通知は重複のない1〜1440分をカンマ区切りで入力してください。", "Check the inputs. Time: HH:mm; blocked hours: 21:30-05:00, separated by semicolons. Idle: 1–120 minutes; alerts: distinct values 1–1440 separated by commas.", "请检查输入。时间为 HH:mm，禁用时段为21:30-05:00，多个用分号分隔。空闲为1至120分钟；通知为不重复的1至1440分钟，用逗号分隔。"))
            }
            candidate.settings.testMode = testCheck.checked
            candidate.settings.autoStart = startupCheck.checked
            let previousAutoStart = SMAppService.mainApp.status == .enabled || SMAppService.mainApp.status == .requiresApproval
            if !candidate.settings.testMode && !AXIsProcessTrusted() {
                let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
                _ = AXIsProcessTrustedWithOptions(options)
                throw NemuError.invalid(accessibilityMessage())
            }
            if monitor.state.settings.testMode && !candidate.settings.testMode {
                let alert = NSAlert(); alert.messageText = t("Macのロックを有効にする", "Enable Mac locking", "启用 Mac 锁定")
                alert.informativeText = t("現在のスケジュールを確認しましたか？禁止時間帯に60秒の保存猶予の後、Macをロックします。", "Have you checked the schedule? Mac will lock after 60 seconds of grace during blocked hours.", "确认过日程了吗？禁用时段开始后给予60秒保存工作，然后锁定 Mac。")
                alert.addButton(withTitle: t("有効にする", "Enable", "启用")); alert.addButton(withTitle: t("戻る", "Back", "返回"))
                modal = true; let result = alert.runModal(); modal = false; monitor.resetTiming(); closeGrace()
                guard result == .alertFirstButtonReturn else { return }
            }
            let startupChanged = previousAutoStart != candidate.settings.autoStart
            if startupChanged {
                if candidate.settings.autoStart { try SMAppService.mainApp.register() }
                else { try SMAppService.mainApp.unregister() }
            }
            do { try store.save(candidate) }
            catch {
                if startupChanged {
                    do {
                        if previousAutoStart { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
                    } catch { throw NemuError.invalid("Could not save settings or restore login item. Check System Settings → General → Login Items.") }
                }
                throw error
            }
            monitor.state = candidate; monitor.configurationSaved(now: Date()); monitoringFailed = false
            closeGrace(); warningPanel?.close(); lastSave = ProcessInfo.processInfo.systemUptime; refresh()
            let message = SMAppService.mainApp.status == .requiresApproval
                ? t("設定を保存しました。自動起動はシステム設定のログイン項目で許可してください。", "Settings saved. Approve automatic startup in System Settings → General → Login Items.", "设置已保存。请在系统设置的登录项中允许自动启动。")
                : t("設定を保存しました。", "Settings saved.", "设置已保存。")
            let alert = NSAlert(); alert.messageText = "PCNemu-kun"; alert.informativeText = message; alert.runModal()
        } catch { showError(error) }
    }
    func stopMonitoring(_ error: Error) {
        monitoringFailed = true; closeGrace(); warningPanel?.close(); refresh()
        showError(NemuError.invalid(t("監視を停止しました。問題を解消して設定を保存すると再開します。\n", "Monitoring stopped. Resolve the issue and save settings to resume.\n", "监控已停止。解决问题后保存设置即可恢复。\n") + error.localizedDescription))
    }
    func showError(_ error: Error) {
        if smokeDirectory != nil { fputs("Smoke error: \(error.localizedDescription)\n", stderr); exit(1) }
        let wasModal = modal; modal = true
        let alert = NSAlert(); alert.alertStyle = .warning; alert.messageText = "PCNemu-kun"
        alert.informativeText = error.localizedDescription; alert.runModal()
        modal = wasModal; monitor.resetTiming(); closeGrace()
    }
}
