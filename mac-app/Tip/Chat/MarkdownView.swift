import AppKit
import Foundation
import SwiftUI

/// Renders markdown: headings, paragraphs, lists, quotes, code blocks, tables and rules, with inline styles and links.
///
/// Foundation's markdown parser splits the text into blocks, and the whole reply is drawn in one text view, so a
/// selection can go across paragraphs, lists and tables. A line break inside a paragraph is kept, since agents often
/// reply with text, such as an email, whose lines matter.
struct MarkdownView: NSViewRepresentable {

    private let markdown: String

    init(_ markdown: String) {
        self.markdown = markdown
    }

    func makeNSView(context: Context) -> MarkdownTextView {
        let view = MarkdownTextView()
        view.show(markdown)
        return view
    }

    func updateNSView(_ view: MarkdownTextView, context: Context) {
        view.show(markdown)
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: MarkdownTextView, context: Context) -> CGSize? {
        return nsView.size(fittingWidth: proposal.width)
    }
}

/// A read-only, selectable text view that sizes itself to its text.
///
/// It uses TextKit 1, because TextKit 2 doesn't lay out tables.
final class MarkdownTextView: NSTextView {

    private var markdown: String?
    private var blocks: [MarkdownBlock] = []
    /// The width the tables were laid out for.
    private var renderedWidth: CGFloat?

    init() {
        let storage = NSTextStorage()
        let layoutManager = NSLayoutManager()
        storage.addLayoutManager(layoutManager)
        let container = NSTextContainer(size: NSSize(width: 0, height: CGFloat.greatestFiniteMagnitude))
        container.widthTracksTextView = true
        container.lineFragmentPadding = 0
        layoutManager.addTextContainer(container)
        super.init(frame: .zero, textContainer: container)

        isEditable = false
        isSelectable = true
        isRichText = true
        drawsBackground = false
        textContainerInset = .zero
        isVerticallyResizable = false
        isHorizontallyResizable = false
        setAccessibilityIdentifier("chat-reply")
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    func show(_ markdown: String) {
        guard markdown != self.markdown else { return }
        self.markdown = markdown
        blocks = MarkdownBlock.parse(markdown)
        render(width: renderedWidth)
    }

    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        renderIfTheTablesNeed(width: newSize.width)
        needsLayout = true
    }

    private func render(width: CGFloat?) {
        renderedWidth = width
        textStorage?.setAttributedString(MarkdownRenderer.render(blocks, width: width))
        needsLayout = true
    }

    // MARK: Copy buttons

    static let copyButtonSize: CGFloat = 20
    private var copyButtons: [CopyButton] = []

    override func layout() {
        super.layout()
        placeCopyButtons()
    }

    /// Puts a copy button in the top-right corner of each code block.
    private func placeCopyButtons() {
        guard let textStorage, let layoutManager, let textContainer else { return }
        layoutManager.ensureLayout(for: textContainer)

        var placed = 0
        textStorage.enumerateAttribute(
            MarkdownRenderer.codeBlockKey,
            in: NSRange(location: 0, length: textStorage.length)
        ) { value, range, _ in
            guard let code = value as? String,
                let style = textStorage.attribute(.paragraphStyle, at: range.location, effectiveRange: nil)
                    as? NSParagraphStyle,
                let block = style.textBlocks.last
            else { return }
            let glyphRange = layoutManager.glyphRange(forCharacterRange: range, actualCharacterRange: nil)
            let rect = layoutManager.boundsRect(for: block, glyphRange: glyphRange)

            if placed == copyButtons.count {
                let button = CopyButton()
                addSubview(button)
                copyButtons.append(button)
            }
            let button = copyButtons[placed]
            button.code = code
            button.frame = NSRect(
                x: rect.maxX - Self.copyButtonSize - 4,
                y: rect.minY + 4,
                width: Self.copyButtonSize,
                height: Self.copyButtonSize
            )
            placed += 1
        }
        for button in copyButtons[placed...] {
            button.removeFromSuperview()
        }
        copyButtons.removeSubrange(placed...)
        window?.invalidateCursorRects(for: self)
    }

    override func accessibilityChildren() -> [Any]? {
        // A text view lists only its text to accessibility, not its subviews.
        return (super.accessibilityChildren() ?? []) + copyButtons
    }

    override func resetCursorRects() {
        super.resetCursorRects()
        // The text view shows the text cursor everywhere, also over its buttons.
        for button in copyButtons {
            addCursorRect(button.frame, cursor: .arrow)
        }
    }

    /// Tables are laid out for a width, so they're laid out again when the width changes.
    private func renderIfTheTablesNeed(width: CGFloat?) {
        guard width != renderedWidth else { return }
        if blocks.contains(where: { if case .table = $0.kind { true } else { false } }) {
            render(width: width)
        } else {
            renderedWidth = width
        }
    }

    /// The size of the text laid out at the width, or at its widest line without one.
    func size(fittingWidth width: CGFloat?) -> CGSize {
        guard let layoutManager, let textContainer else { return .zero }
        let width = width.flatMap { $0.isFinite ? $0 : nil }
        let previousWidth = renderedWidth
        renderIfTheTablesNeed(width: width)
        defer { renderIfTheTablesNeed(width: previousWidth) }
        let previousSize = textContainer.size
        textContainer.size = NSSize(
            width: width ?? CGFloat.greatestFiniteMagnitude,
            height: CGFloat.greatestFiniteMagnitude
        )
        layoutManager.ensureLayout(for: textContainer)
        let used = layoutManager.usedRect(for: textContainer)
        textContainer.size = previousSize
        return CGSize(width: ceil(width ?? used.width), height: ceil(used.height))
    }
}

/// A button that copies a code block's code, and shows a check mark for a moment after.
private final class CopyButton: NSButton {

    var code = ""
    private var resetWork: DispatchWorkItem?

    init() {
        super.init(frame: .zero)
        isBordered = false
        bezelStyle = .regularSquare
        imagePosition = .imageOnly
        contentTintColor = .secondaryLabelColor
        showIcon(copied: false)
        target = self
        action = #selector(copyCode)
        setAccessibilityIdentifier("chat-code-copy")
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func showIcon(copied: Bool) {
        let label = copied ? R.string.localizable.chatCopied() : R.string.localizable.chatCopy()
        image = NSImage(systemSymbolName: copied ? "checkmark" : "doc.on.doc", accessibilityDescription: label)
        toolTip = label
        setAccessibilityLabel(label)
    }

    @objc private func copyCode() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(code, forType: .string)
        showIcon(copied: true)
        resetWork?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.showIcon(copied: false) }
        resetWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5, execute: work)
    }
}

/// Turns markdown blocks into one attributed string.
enum MarkdownRenderer {

    /// Marks a code block's text, with the code to copy as its value.
    static let codeBlockKey = NSAttributedString.Key("MarkdownCodeBlock")

    private static let bodyFont = NSFont.systemFont(ofSize: NSFont.systemFontSize)
    private static let codeFont = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
    private static let shadeColor = NSColor(name: nil) { appearance in
        let isDark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        return isDark ? NSColor.white.withAlphaComponent(0.1) : NSColor.black.withAlphaComponent(0.06)
    }

    /// Tables fit in the width, or are as wide as their text without one.
    static func render(_ blocks: [MarkdownBlock], width: CGFloat?) -> NSAttributedString {
        let result = NSMutableAttributedString()
        // Consecutive quoted blocks share one quote, with one bar beside them.
        var quote: NSTextBlock?

        for (index, block) in blocks.enumerated() {
            let previous = index > 0 ? blocks[index - 1] : nil
            var spacing: CGFloat =
                previous == nil ? 0 : (previous?.listID != nil && previous?.listID == block.listID ? 4 : 8)
            if case .header = block.kind, previous != nil {
                spacing += 4
            }

            var textBlocks: [NSTextBlock] = []
            if block.isQuote {
                if let quote, previous?.isQuote == true {
                    textBlocks.append(quote)
                } else {
                    let newQuote = fullWidthBlock()
                    newQuote.setWidth(3, type: .absoluteValueType, for: .border, edge: .minX)
                    newQuote.setBorderColor(NSColor.secondaryLabelColor.withAlphaComponent(0.5), for: .minX)
                    newQuote.setWidth(9, type: .absoluteValueType, for: .padding, edge: .minX)
                    newQuote.setWidth(spacing, type: .absoluteValueType, for: .margin, edge: .minY)
                    spacing = 0
                    quote = newQuote
                    textBlocks.append(newQuote)
                }
            } else {
                quote = nil
            }
            let color = block.isQuote ? NSColor.secondaryLabelColor : NSColor.labelColor

            switch block.kind {
            case .paragraph:
                result.append(paragraph(block, font: bodyFont, color: color, spacing: spacing, textBlocks: textBlocks))
            case .header(let level):
                let font = NSFont.systemFont(
                    ofSize: level == 1 ? 18 : level == 2 ? 16 : 14,
                    weight: level == 1 ? .bold : .semibold
                )
                result.append(paragraph(block, font: font, color: color, spacing: spacing, textBlocks: textBlocks))
            case .code:
                // A block's background also covers its margin, so the space above is an outer block's margin.
                let space = fullWidthBlock()
                space.setWidth(spacing, type: .absoluteValueType, for: .margin, edge: .minY)
                let code = fullWidthBlock()
                code.backgroundColor = shadeColor
                code.setWidth(8, type: .absoluteValueType, for: .padding)
                // Room for the copy button.
                code.setWidth(MarkdownTextView.copyButtonSize + 8, type: .absoluteValueType, for: .padding, edge: .maxX)
                let text = NSMutableAttributedString(
                    attributedString: paragraph(
                        block,
                        font: codeFont,
                        color: color,
                        spacing: 0,
                        textBlocks: textBlocks + [space, code]
                    )
                )
                text.addAttribute(
                    codeBlockKey,
                    value: String(block.content.characters),
                    range: NSRange(location: 0, length: text.length)
                )
                result.append(text)
            case .thematicBreak:
                let rule = fullWidthBlock()
                rule.setWidth(1, type: .absoluteValueType, for: .border, edge: .maxY)
                rule.setBorderColor(.separatorColor, for: .maxY)
                rule.setWidth(spacing + 4, type: .absoluteValueType, for: .margin, edge: .minY)
                rule.setWidth(4, type: .absoluteValueType, for: .margin, edge: .maxY)
                let style = paragraphStyle(for: block, spacing: 0, textBlocks: textBlocks + [rule])
                result.append(
                    NSAttributedString(
                        string: "\n",
                        attributes: [.font: NSFont.systemFont(ofSize: 1), .paragraphStyle: style]
                    )
                )
            case .table(let rows):
                result.append(
                    table(rows, width: width, color: color, spacing: spacing, textBlocks: textBlocks)
                )
            }
        }

        // Every block ends with a line break; the last one isn't needed, unless it ends a rule.
        if let last = blocks.last, result.length > 0, !isThematicBreak(last) {
            result.deleteCharacters(in: NSRange(location: result.length - 1, length: 1))
        }
        return result
    }

    /// A block as wide as the text; without a width, TextKit doesn't lay out or draw a block.
    private static func fullWidthBlock() -> NSTextBlock {
        let block = NSTextBlock()
        block.setContentWidth(100, type: .percentageValueType)
        return block
    }

    private static func isThematicBreak(_ block: MarkdownBlock) -> Bool {
        if case .thematicBreak = block.kind { true } else { false }
    }

    /// A block's text and its line break, with the spacing before its first line only.
    private static func paragraph(
        _ block: MarkdownBlock,
        font: NSFont,
        color: NSColor,
        spacing: CGFloat,
        textBlocks: [NSTextBlock]
    ) -> NSAttributedString {
        let text = inline(block.content, font: font, color: color)
        if let marker = block.listMarker {
            text.insert(
                NSAttributedString(string: "\t\(marker)\t", attributes: [.font: bodyFont, .foregroundColor: color]),
                at: 0
            )
        }
        text.append(NSAttributedString(string: "\n", attributes: [.font: font, .foregroundColor: color]))

        let fullRange = NSRange(location: 0, length: text.length)
        text.addAttribute(
            .paragraphStyle,
            value: paragraphStyle(for: block, spacing: 0, textBlocks: textBlocks),
            range: fullRange
        )
        let firstParagraph = (text.string as NSString).paragraphRange(for: NSRange(location: 0, length: 0))
        text.addAttribute(
            .paragraphStyle,
            value: paragraphStyle(for: block, spacing: spacing, textBlocks: textBlocks),
            range: firstParagraph
        )
        return text
    }

    private static func paragraphStyle(
        for block: MarkdownBlock,
        spacing: CGFloat,
        textBlocks: [NSTextBlock]
    ) -> NSParagraphStyle {
        let style = NSMutableParagraphStyle()
        style.paragraphSpacingBefore = spacing
        style.textBlocks = textBlocks
        if block.listDepth > 0 {
            // The marker sits right-aligned in a column before the item's text.
            let indent = CGFloat(block.listDepth - 1) * 20
            style.tabStops = [
                NSTextTab(textAlignment: .right, location: indent + 14),
                NSTextTab(textAlignment: .left, location: indent + 20),
            ]
            style.firstLineHeadIndent = block.listMarker == nil ? indent + 20 : indent
            style.headIndent = indent + 20
        }
        return style
    }

    private static let columnSpacing: CGFloat = 16

    private static func table(
        _ rows: [MarkdownBlock.TableRow],
        width: CGFloat?,
        color: NSColor,
        spacing: CGFloat,
        textBlocks: [NSTextBlock]
    ) -> NSAttributedString {
        let headerFont = NSFont.systemFont(ofSize: NSFont.systemFontSize, weight: .semibold)
        let cells = rows.map { row in
            row.cells.map { inline($0, font: row.isHeader ? headerFont : bodyFont, color: color) }
        }
        let quoteWidth: CGFloat = textBlocks.isEmpty ? 0 : 12
        let columnWidths = columnWidths(cells, width: width.map { $0 - quoteWidth })

        let table = NSTextTable()
        table.numberOfColumns = max(columnWidths.count, 1)
        table.layoutAlgorithm = .fixedLayoutAlgorithm
        table.collapsesBorders = true
        table.setContentWidth(
            columnWidths.reduce(0, +) + columnSpacing * CGFloat(max(columnWidths.count - 1, 0)),
            type: .absoluteValueType
        )
        table.setWidth(spacing, type: .absoluteValueType, for: .margin, edge: .minY)

        let result = NSMutableAttributedString()
        for (rowIndex, row) in rows.enumerated() {
            for (column, text) in cells[rowIndex].enumerated() {
                let cell = NSTextTableBlock(
                    table: table,
                    startingRow: rowIndex,
                    rowSpan: 1,
                    startingColumn: column,
                    columnSpan: 1
                )
                cell.setContentWidth(columnWidths[column], type: .absoluteValueType)
                cell.setWidth(3, type: .absoluteValueType, for: .padding, edge: .minY)
                cell.setWidth(row.isHeader ? 6 : 3, type: .absoluteValueType, for: .padding, edge: .maxY)
                if column < columnWidths.count - 1 {
                    cell.setWidth(columnSpacing, type: .absoluteValueType, for: .padding, edge: .maxX)
                }
                if row.isHeader {
                    cell.setWidth(1, type: .absoluteValueType, for: .border, edge: .maxY)
                    cell.setBorderColor(.separatorColor, for: .maxY)
                }
                let font = row.isHeader ? headerFont : bodyFont
                text.append(NSAttributedString(string: "\n", attributes: [.font: font, .foregroundColor: color]))
                let style = NSMutableParagraphStyle()
                style.textBlocks = textBlocks + [cell]
                text.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: text.length))
                result.append(text)
            }
        }
        return result
    }

    /// Each column is as wide as its widest cell. When they don't fit, the narrow columns keep their width and the
    /// wide ones share what's left equally, wrapping their text.
    private static func columnWidths(_ cells: [[NSAttributedString]], width: CGFloat?) -> [CGFloat] {
        let columnCount = cells.map(\.count).max() ?? 0
        var ideal = Array(repeating: CGFloat(1), count: columnCount)
        for row in cells {
            for (column, text) in row.enumerated() {
                ideal[column] = max(
                    ideal[column],
                    ceil(text.boundingRect(with: .zero, options: [.usesLineFragmentOrigin]).width) + 2
                )
            }
        }
        let spacing = columnSpacing * CGFloat(max(columnCount - 1, 0))
        guard let width, ideal.reduce(0, +) + spacing > width else { return ideal }

        var widths = ideal
        var remaining = max(width - spacing, CGFloat(columnCount))
        var columnsLeft = columnCount
        for column in ideal.indices.sorted(by: { ideal[$0] < ideal[$1] }) {
            widths[column] = max(min(ideal[column], remaining / CGFloat(columnsLeft)), 1)
            remaining -= widths[column]
            columnsLeft -= 1
        }
        return widths
    }

    /// Inline styles: bold, italic, code, strikethrough and links.
    private static func inline(_ content: AttributedString, font: NSFont, color: NSColor) -> NSMutableAttributedString {
        let result = NSMutableAttributedString()
        for run in content.runs {
            let intent = run.inlinePresentationIntent ?? []
            var runFont = font
            if intent.contains(.code) {
                let isBold = intent.contains(.stronglyEmphasized) || font.fontDescriptor.symbolicTraits.contains(.bold)
                runFont = NSFont.monospacedSystemFont(
                    ofSize: font.pointSize - 1,
                    weight: isBold ? .semibold : .regular
                )
            } else if intent.contains(.stronglyEmphasized) {
                runFont = NSFontManager.shared.convert(runFont, toHaveTrait: .boldFontMask)
            }
            if intent.contains(.emphasized) {
                runFont = NSFontManager.shared.convert(runFont, toHaveTrait: .italicFontMask)
            }
            var attributes: [NSAttributedString.Key: Any] = [.font: runFont, .foregroundColor: color]
            if intent.contains(.strikethrough) {
                attributes[.strikethroughStyle] = NSUnderlineStyle.single.rawValue
            }
            if let link = run.link {
                attributes[.link] = link
            }
            result.append(NSAttributedString(string: String(content[run.range].characters), attributes: attributes))
        }
        return result
    }
}

struct MarkdownBlock: Identifiable {

    enum Kind {
        case paragraph
        case header(level: Int)
        case code
        case thematicBreak
        case table(rows: [TableRow])
    }

    struct TableRow {
        let id: Int
        let isHeader: Bool
        var cells: [AttributedString]
    }

    let id: Int
    var kind: Kind
    var content: AttributedString
    /// How many lists the block is in.
    var listDepth = 0
    /// The outermost list the block is in.
    var listID: Int?
    /// The bullet or number, on the first block of a list item.
    var listMarker: String?
    var isQuote = false

    static func parse(_ markdown: String) -> [MarkdownBlock] {
        let options = AttributedString.MarkdownParsingOptions(
            interpretedSyntax: .full,
            failurePolicy: .returnPartiallyParsedIfPossible
        )
        guard let parsed = try? AttributedString(markdown: keepingLineBreaks(markdown), options: options) else {
            return [MarkdownBlock(id: 0, kind: .paragraph, content: AttributedString(markdown))]
        }

        var blocks: [MarkdownBlock] = []
        var markedItems: Set<Int> = []

        for (intent, range) in parsed.runs[\.presentationIntent] {
            let content = AttributedString(parsed[range])
            // The components go from the innermost block outward.
            guard let intent, let innermost = intent.components.first else {
                blocks.append(MarkdownBlock(id: -(blocks.count + 1), kind: .paragraph, content: content))
                continue
            }
            let components = intent.components

            if let table = components.first(where: { if case .table = $0.kind { true } else { false } }) {
                appendTableCell(content, components: components, table: table, to: &blocks)
                continue
            }

            var block = MarkdownBlock(id: innermost.identity, kind: .paragraph, content: content)
            switch innermost.kind {
            case .header(let level):
                block.kind = .header(level: level)
            case .codeBlock:
                block.kind = .code
                if block.content.characters.last == "\n" {
                    block.content.characters.removeLast()
                }
            case .thematicBreak:
                block.kind = .thematicBreak
            default:
                break
            }

            for (index, component) in components.enumerated() {
                switch component.kind {
                case .orderedList, .unorderedList:
                    // The last one is the outermost.
                    block.listID = component.identity
                case .listItem(let ordinal):
                    block.listDepth += 1
                    // Mark only the item's first block, with the innermost item's bullet or number.
                    if block.listMarker == nil && !markedItems.contains(component.identity) && block.listDepth == 1 {
                        markedItems.insert(component.identity)
                        let isOrdered =
                            index + 1 < components.count
                            && { if case .orderedList = components[index + 1].kind { true } else { false } }()
                        block.listMarker = isOrdered ? "\(ordinal)." : "•"
                    }
                case .blockQuote:
                    block.isQuote = true
                default:
                    break
                }
            }

            blocks.append(block)
        }

        return blocks
    }

    private static func appendTableCell(
        _ cell: AttributedString,
        components: [PresentationIntent.IntentType],
        table: PresentationIntent.IntentType,
        to blocks: inout [MarkdownBlock]
    ) {
        guard
            let row = components.first(where: {
                switch $0.kind {
                case .tableHeaderRow, .tableRow: true
                default: false
                }
            })
        else { return }
        let isHeader = if case .tableHeaderRow = row.kind { true } else { false }

        if let last = blocks.indices.last, blocks[last].id == table.identity,
            case .table(var rows) = blocks[last].kind
        {
            if let lastRow = rows.indices.last, rows[lastRow].id == row.identity {
                rows[lastRow].cells.append(cell)
            } else {
                rows.append(TableRow(id: row.identity, isHeader: isHeader, cells: [cell]))
            }
            blocks[last].kind = .table(rows: rows)
        } else {
            let rows = [TableRow(id: row.identity, isHeader: isHeader, cells: [cell])]
            blocks.append(MarkdownBlock(id: table.identity, kind: .table(rows: rows), content: AttributedString()))
        }
    }

    /// Ends each line that the next line continues, in the same paragraph, with a hard line break (`\`), so the line
    /// break is shown instead of being joined into a space. Lines in code blocks, and lines before a new block, stay as
    /// they are.
    static func keepingLineBreaks(_ markdown: String) -> String {
        let lines = markdown.components(separatedBy: "\n")
        var result: [String] = []
        var isInCodeBlock = false

        for (index, line) in lines.enumerated() {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            if isFence(trimmed) {
                isInCodeBlock.toggle()
                result.append(line)
                continue
            }
            let next = index + 1 < lines.count ? lines[index + 1].trimmingCharacters(in: .whitespaces) : ""
            let continues =
                !isInCodeBlock && !trimmed.isEmpty && !isSingleLineBlock(trimmed) && !startsBlock(next)
                && !trimmed.hasSuffix("\\")
            result.append(continues ? line + "\\" : line)
        }
        return result.joined(separator: "\n")
    }

    private static func isFence(_ line: String) -> Bool {
        return line.hasPrefix("```") || line.hasPrefix("~~~")
    }

    /// A line that is a whole block by itself: a heading, a table row or a rule.
    private static func isSingleLineBlock(_ line: String) -> Bool {
        return line.hasPrefix("#") || line.hasPrefix("|") || isRule(line)
    }

    private static func isRule(_ line: String) -> Bool {
        return line.range(of: #"^([-*_])(\s*\1){2,}\s*$"#, options: .regularExpression) != nil
    }

    /// Whether the line starts a new block, so the line before it doesn't continue into it.
    private static func startsBlock(_ line: String) -> Bool {
        if line.isEmpty || isSingleLineBlock(line) || isFence(line) || line.hasPrefix(">") {
            return true
        }
        return line.range(of: #"^([-*+]|\d+[.)])(\s|$)"#, options: .regularExpression) != nil
    }
}
