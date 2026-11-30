import AppKit

let arguments = CommandLine.arguments
let smokeIndex = arguments.firstIndex(of: "--smoke-test")
let smokeDirectory: URL?
if let smokeIndex {
    guard smokeIndex + 1 < arguments.count else { fputs("--smoke-test requires an isolated output directory\n", stderr); exit(2) }
    smokeDirectory = URL(fileURLWithPath: arguments[smokeIndex + 1], isDirectory: true)
} else { smokeDirectory = nil }

if smokeDirectory != nil { fputs("Initializing native app\n", stderr) }
let app = NSApplication.shared
if smokeDirectory == nil, let identifier = Bundle.main.bundleIdentifier,
   let running = NSRunningApplication.runningApplications(withBundleIdentifier: identifier).first(where: { $0.processIdentifier != ProcessInfo.processInfo.processIdentifier }) {
    DistributedNotificationCenter.default().postNotificationName(NSNotification.Name("com.kajid777.pcnemukun.show"), object: nil, userInfo: nil, deliverImmediately: true)
    running.activate(options: [.activateIgnoringOtherApps]); exit(0)
}
app.setActivationPolicy(.regular)
do {
    let controller = try AppController(smokeDirectory: smokeDirectory)
    app.delegate = controller
    if smokeDirectory != nil { fputs("Starting AppKit event loop\n", stderr) }
    withExtendedLifetime(controller) { app.run() }
} catch {
    if smokeDirectory != nil { fputs("\(error.localizedDescription)\n", stderr); exit(1) }
    let alert = NSAlert(); alert.messageText = "PCNemu-kun"
    alert.informativeText = "保存データを読み込めません。監視は開始していません。\nCould not read saved data. Monitoring has not started.\n无法读取保存数据，未启动监控。\n\n\(error.localizedDescription)"
    alert.alertStyle = .critical; alert.runModal(); exit(1)
}
