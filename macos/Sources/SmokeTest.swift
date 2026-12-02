import AppKit

extension AppController {
    // Isolated UI checks never start monitoring, request permissions, or register login items.
    func smokeTest(output: URL) {
        fputs("Running native UI checks\n", stderr)
        do {
            try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
            func require(_ value: @autoclosure () -> Bool, _ message: String) throws {
                if !value() { throw NemuError.invalid("Smoke test: \(message)") }
            }
            try require(window.isOpaque == false && window.backgroundColor == .clear, "transparent window")
            func stableCoordinates() -> Bool {
                abs(surface.bounds.width - 1200) < 0.001 && abs(surface.bounds.height - 1050) < 0.001
            }
            try require(stableCoordinates(), "stable design coordinates: \(surface.bounds)")
            let originalSize = window.contentLayoutRect.size
            window.setContentSize(NSSize(width: originalSize.width - 11.25, height: originalSize.height - 9.5))
            try require(stableCoordinates(), "fractional window sizing preserves design coordinates: \(surface.bounds)")
            window.setContentSize(originalSize)
            try require(!surface.containsArtwork(.zero), "outside frame remains transparent")
            try require(surface.containsArtwork(NSPoint(x: 600, y: 400)), "visible frame hit testing")
            try require(clickSound != nil, "bundled button sound")
            let outlines = Artwork.outlines()
            try require(outlines.count == 5, "five shaped navigation buttons")
            for name in ["Setting", "Home", "Schedule", "Minimize", "Close"] {
                let outline = outlines[name]!
                let center = NSPoint(x: outline.boundingBox.midX, y: outline.boundingBox.midY)
                try require(outline.contains(center), "button \(name) center clickable")
                try require(!outline.contains(.zero), "button \(name) outside not clickable")
                let button = surface.subviews.compactMap { $0 as? ArtButton }.first { $0.toolTip == name }!
                try require(button.hitTest(center) === button, "button \(name) visible position matches hit test")
                try require(button.hitTest(.zero) == nil, "button \(name) rejects outside")
            }
            window.makeKeyAndOrderFront(nil)
            let edited = "21:30-05:00; 12:00-13:00"
            ranges[0].stringValue = edited
            resetField.stringValue = "05:30"
            for language in ["ja", "en", "zh"] {
                fputs("Rendering language: \(language)\n", stderr)
                changeLanguage(language)
                try require(pages[2].loginLabel?.contains("Mac") == true, "Mac-specific login label")
                try require(monitor.state.settings.language == language, "language changes")
                try require(ranges[0].stringValue == edited && resetField.stringValue == "05:30", "language preserves unsaved inputs")
                let stored = try store.load()
                try require(stored.settings.language == language, "language persists")
                for page in 0..<3 {
                    selectPage(page, playSound: false)
                    try require(pages.filter { !$0.isHidden }.count == 1 && !pages[page].isHidden, "one active page")
                    window.displayIfNeeded()
                    guard let bitmap = surface.bitmapImageRepForCachingDisplay(in: surface.bounds) else {
                        throw NemuError.invalid("Could not capture UI")
                    }
                    surface.cacheDisplay(in: surface.bounds, to: bitmap)
                    try require(bitmap.pixelsWide > 600 && bitmap.pixelsHigh > 600, "native screen resolution")
                    try bitmap.representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent("\(language)-\(page).png"))
                }
            }
            var saved = monitor.state
            saved.days[0].ranges = try Rules.parseRanges("21:30-05:00")
            saved.settings.resetMinute = 330
            saved.bypassDays.insert(monitor.day)
            saved.usage[monitor.day] = 1234
            try store.save(saved)
            let loaded = try store.load()
            try require(loaded == saved, "settings, usage, and pause survive reload")
            print("Passed native AppKit smoke test: 3 screens x 3 languages, transparent frame, button contours, input preservation, audio resource, isolated persistence.")
            fflush(stdout)
            exit(0)
        } catch { fputs("\(error.localizedDescription)\n", stderr); exit(1) }
    }
}
