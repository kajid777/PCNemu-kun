import AppKit

enum Artwork {
    static var resourceURL: URL { Bundle.main.resourceURL! }
    static func image(_ name: String) -> NSImage {
        guard let image = NSImage(contentsOf: resourceURL.appendingPathComponent(name)) else {
            fatalError("Missing bundled artwork: \(name)")
        }
        return image
    }
    static func valueFont(_ size: CGFloat, language: String) -> NSFont {
        // Looking up optional fonts by name can synchronously launch macOS's
        // font-download dialog (including for Osaka). The system font API uses
        // installed fonts and supplies local Japanese/Chinese glyph fallbacks.
        return .monospacedSystemFont(ofSize: size, weight: .regular)
    }
    static func path(_ text: String) -> CGPath {
        let tokens = text.replacingOccurrences(of: ",", with: " ").split(whereSeparator: { $0.isWhitespace })
        let path = CGMutablePath()
        var i = 0
        while i < tokens.count {
            let token = tokens[i]; i += 1
            if token == "Z" { path.closeSubpath(); continue }
            guard i + 1 < tokens.count, let x = Double(tokens[i]), let y = Double(tokens[i+1]) else {
                fatalError("Invalid button outline")
            }
            i += 2
            if token == "M" { path.move(to: CGPoint(x: x, y: y)) }
            else if token == "L" { path.addLine(to: CGPoint(x: x, y: y)) }
            else { fatalError("Unsupported outline command") }
        }
        return path
    }
    static func outlines() -> [String: CGPath] {
        let data = try! Data(contentsOf: resourceURL.appendingPathComponent("ButtonPaths.json"))
        let items = try! JSONSerialization.jsonObject(with: data) as! [String: [String: Any]]
        return items.mapValues { path($0["path"] as! String) }
    }
    static var panelClip: NSBezierPath {
        let path = NSBezierPath()
        path.move(to: NSPoint(x: 10, y: 0)); path.line(to: NSPoint(x: 497, y: 0))
        path.curve(to: NSPoint(x: 554, y: 55), controlPoint1: NSPoint(x: 530, y: 0), controlPoint2: NSPoint(x: 550, y: 20))
        path.line(to: NSPoint(x: 554, y: 348))
        path.curve(to: NSPoint(x: 497, y: 409), controlPoint1: NSPoint(x: 554, y: 390), controlPoint2: NSPoint(x: 535, y: 409))
        path.line(to: NSPoint(x: 20, y: 409))
        path.curve(to: NSPoint(x: 0, y: 389), controlPoint1: NSPoint(x: 0, y: 409), controlPoint2: NSPoint(x: 0, y: 400))
        path.line(to: NSPoint(x: 0, y: 48))
        path.curve(to: NSPoint(x: 10, y: 0), controlPoint1: NSPoint(x: 0, y: 20), controlPoint2: NSPoint(x: 3, y: 7))
        path.close(); return path
    }
}

class FlippedView: NSView {
    override var isFlipped: Bool { true }
}

final class ArtSurface: FlippedView {
    let artwork = Artwork.image("FrameShellShaped.png")
    let bitmap: NSBitmapImageRep
    override init(frame: NSRect) {
        bitmap = NSBitmapImageRep(data: try! Data(contentsOf: Artwork.resourceURL.appendingPathComponent("FrameShellShaped.png")))!
        super.init(frame: frame)
    }
    required init?(coder: NSCoder) { fatalError() }
    override var isOpaque: Bool { false }
    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        // AppKit rounds window frames differently across display scale factors.
        // Keep artwork and hit regions in one fixed coordinate system.
        super.setBoundsSize(NSSize(width: 1200, height: 1050))
    }
    override func draw(_ dirtyRect: NSRect) {
        NSGraphicsContext.current?.imageInterpolation = .high
        artwork.draw(in: bounds, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
    }
    func containsArtwork(_ p: NSPoint) -> Bool {
        let x = Int(p.x / bounds.width * CGFloat(bitmap.pixelsWide))
        let y = Int(p.y / bounds.height * CGFloat(bitmap.pixelsHigh))
        guard x >= 0, y >= 0, x < bitmap.pixelsWide, y < bitmap.pixelsHigh else { return false }
        return (bitmap.colorAt(x: x, y: y)?.alphaComponent ?? 0) > 0.1
    }
    override func hitTest(_ point: NSPoint) -> NSView? {
        let local = convert(point, from: superview)
        return containsArtwork(local) ? super.hitTest(point) : nil
    }
    override func mouseDown(with event: NSEvent) { window?.performDrag(with: event) }
}

final class PanelSurface: FlippedView {
    var image: NSImage { didSet { needsDisplay = true } }
    var loginLabel: String? { didSet { needsDisplay = true } }
    init(name: String) {
        image = Artwork.image(name)
        super.init(frame: NSRect(x: 282, y: 288, width: 620, height: 458))
        bounds = NSRect(x: 0, y: 0, width: 554, height: 409)
    }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ dirtyRect: NSRect) {
        NSGraphicsContext.saveGraphicsState()
        Artwork.panelClip.addClip()
        NSGraphicsContext.current?.imageInterpolation = .high
        image.draw(in: bounds, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        if let loginLabel, let source = image.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            // Reuse a neighboring empty strip of the original blue material to
            // cover the Windows-specific caption, then draw the Mac caption.
            let target = NSRect(x: 98, y: 244, width: 304, height: 17)
            let sx = CGFloat(source.width) / 554, sy = CGFloat(source.height) / 409
            let strip = CGRect(x: 98 * sx, y: 240 * sy, width: 304 * sx, height: sy).integral
            if let background = source.cropping(to: strip) {
                NSImage(cgImage: background, size: target.size).draw(in: target, from: .zero,
                    operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            }
            (loginLabel as NSString).draw(in: target, withAttributes: [
                .font: Artwork.valueFont(11, language: ""), .foregroundColor: NSColor.white])
        }
        NSGraphicsContext.restoreGraphicsState()
    }
    override func mouseDown(with event: NSEvent) { window?.performDrag(with: event) }
}

final class ArtButton: NSControl {
    var onClick: () -> Void
    var outline: CGPath?
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    init(frame: NSRect, label: String, outline: CGPath? = nil, action: @escaping () -> Void) {
        self.onClick = action; self.outline = outline
        super.init(frame: frame)
        focusRingType = .none
        setAccessibilityElement(true); setAccessibilityRole(.button); setAccessibilityLabel(label)
        toolTip = label
    }
    required init?(coder: NSCoder) { fatalError() }
    func contains(_ point: NSPoint) -> Bool { outline?.contains(point) ?? bounds.contains(point) }
    override func hitTest(_ point: NSPoint) -> NSView? {
        let local = convert(point, from: superview)
        return !isHidden && contains(local) ? self : nil
    }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {
        guard isEnabled else { return }
        window?.makeFirstResponder(self)
        while let next = window?.nextEvent(matching: [.leftMouseDragged, .leftMouseUp]) {
            if next.type == .leftMouseUp {
                if contains(convert(next.locationInWindow, from: nil)) { onClick() }
                break
            }
        }
    }
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 49 || event.keyCode == 36 { onClick() } else { super.keyDown(with: event) }
    }
    override func accessibilityPerformPress() -> Bool { onClick(); return true }
}

final class ArtCheck: NSControl {
    var checked: Bool { didSet { needsDisplay = true; setAccessibilityValue(checked) } }
    var onClick: () -> Void
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    init(x: CGFloat, y: CGFloat, width: CGFloat, label: String, checked: Bool, action: @escaping () -> Void) {
        self.checked = checked; onClick = action
        super.init(frame: NSRect(x: x, y: y, width: width, height: 18))
        focusRingType = .none
        setAccessibilityElement(true); setAccessibilityRole(.checkBox)
        setAccessibilityLabel(label); setAccessibilityValue(checked)
    }
    required init?(coder: NSCoder) { fatalError() }
    override func draw(_ dirtyRect: NSRect) {
        NSColor.white.setStroke(); NSBezierPath(rect: NSRect(x: 0.5, y: 2.5, width: 13, height: 13)).stroke()
        if checked {
            let tick = NSBezierPath(); tick.lineWidth = 2; tick.move(to: NSPoint(x: 3, y: 9))
            tick.line(to: NSPoint(x: 6, y: 12)); tick.line(to: NSPoint(x: 12, y: 5)); tick.stroke()
        }
    }
    func toggle() { checked.toggle(); onClick() }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) { window?.makeFirstResponder(self); toggle() }
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 49 { toggle() } else { super.keyDown(with: event) }
    }
    override func accessibilityPerformPress() -> Bool { toggle(); return true }
}

final class NemuWindow: NSWindow {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
}
