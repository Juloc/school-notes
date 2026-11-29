import JuNotesCore
import SwiftUI
import UIKit

/// The favourite pens (PLAN-1.0 B1): up to five pens in a narrow bar under the title, one tap to change, a long press to change the pen. It stands beside the tool box
/// of the system (squeeze and double tap stay), and the app opens with the pen she used last. Kept on this iPad.
struct FavoritePensBar: View {
    @Environment(AppModel.self) private var model
    @State private var editing: FavoritePen?

    var body: some View {
        HStack(spacing: 18) {
            ForEach(model.favoritePens.pens) { pen in
                swatch(pen)
                    .contentShape(Rectangle())
                    .onTapGesture { model.selectPen(pen.id) }
                    .onLongPressGesture(minimumDuration: 0.5) { editing = pen }
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel(label(pen))
                    .accessibilityAddTraits(pen.id == model.favoritePens.selected ? [.isButton, .isSelected] : .isButton)
                    .accessibilityHint("Lange drücken, um den Stift zu ändern")
            }
            if model.favoritePens.pens.count < FavoritePens.maximum {
                Button { model.addPen() } label: { Image(systemName: "plus.circle").font(.title3) }
                    .accessibilityLabel("Stift hinzufügen")
            }
            Spacer()
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 6)
        .background(.bar)
        .sheet(item: $editing) { PenEditor(pen: $0) }
    }

    private func swatch(_ pen: FavoritePen) -> some View {
        let selected = pen.id == model.favoritePens.selected
        let size = CGFloat(14 + min(pen.width, 12))
        return ZStack {
            if pen.tool == .marker {
                Capsule().fill(Color(hex: pen.color).opacity(0.75)).frame(width: 34, height: 18)
            } else {
                Circle().fill(Color(hex: pen.color)).frame(width: size, height: size)
                if pen.tool == .pencil { Circle().strokeBorder(.white.opacity(0.6), style: StrokeStyle(lineWidth: 1, dash: [2, 2])).frame(width: size, height: size) }
            }
        }
        .frame(width: 40, height: 32)
        .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Brand.accent, lineWidth: selected ? 2.5 : 0))
    }

    private func label(_ pen: FavoritePen) -> String {
        let kind = switch pen.tool {
        case .marker: pen.straight ? "Gerader Textmarker" : "Textmarker"
        case .pencil: "Bleistift"
        default: "Stift"
        }
        return pen.id == model.favoritePens.selected ? "\(kind), gewählt" : kind
    }
}

/// Changes one favourite pen: the ink, the colour, the thickness; a marker can be pulled straight.
struct PenEditor: View {
    let pen: FavoritePen
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var tool: StrokeTool
    @State private var color: Color
    @State private var width: Double
    @State private var straight: Bool

    init(pen: FavoritePen) {
        self.pen = pen
        _tool = State(initialValue: pen.tool)
        _color = State(initialValue: Color(hex: pen.color))
        _width = State(initialValue: pen.width)
        _straight = State(initialValue: pen.straight)
    }

    var body: some View {
        NavigationStack {
            Form {
                Picker("Art", selection: $tool) {
                    Text("Stift").tag(StrokeTool.pen)
                    Text("Textmarker").tag(StrokeTool.marker)
                    Text("Bleistift").tag(StrokeTool.pencil)
                }
                .pickerStyle(.segmented)
                ColorPicker("Farbe", selection: $color, supportsOpacity: false)
                VStack(alignment: .leading) {
                    Text("Stärke")
                    Slider(value: $width, in: FavoritePen.widthRange(for: tool))
                }
                if tool == .marker { Toggle("Gerade ziehen", isOn: $straight) }
                if model.favoritePens.pens.count > 1 {
                    Button("Stift entfernen", role: .destructive) {
                        model.removePen(pen.id)
                        dismiss()
                    }
                }
            }
            .navigationTitle("Stift ändern")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Fertig") {
                        model.updatePen(FavoritePen(id: pen.id, tool: tool, color: StrokeConversion.hex(UIColor(color)), width: width, straight: straight))
                        dismiss()
                    }
                }
            }
        }
        .presentationDetents([.medium])
    }
}
