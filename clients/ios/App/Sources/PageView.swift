import JuNotesCore
import SwiftUI
import UIKit

/// One page: paper, printed lines and the drawing. The strokes load from the local database first.
struct PageView: View {
    let page: Page
    let notebook: Notebook
    let displayWidth: CGFloat
    let onStrokeCount: (Int) -> Void
    let onNearBottom: () -> Void
    /// She wrote on this page or tapped it: it is the page she is on (review C5).
    var onActive: () -> Void = {}

    @Environment(AppModel.self) private var model
    @State private var strokes: [Stroke]?
    @State private var scanImage: UIImage?
    @State private var pdfImage: UIImage?
    @State private var paperImage: UIImage?
    @State private var showSolution = false
    @State private var objects: [PageObject] = []
    @State private var handle = CanvasHandle()

    var body: some View {
        let logical = PageGeometry.size(for: notebook, page: page)
        let height = displayWidth * logical.height / logical.width

        ZStack {
            Color.white
            if let paper = page.customPaper {
                // a template of her own instead of the printed paper
                if let paperImage {
                    Image(uiImage: paperImage).resizable().scaledToFit().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    VStack(spacing: 8) { ProgressView(); Text(AssetFiles.exists(paper.assetID) ? "Vorlage wird geöffnet" : "Vorlage wird vom Server geholt").font(.footnote).foregroundStyle(.secondary) }
                }
            } else {
                PageBackground(template: page.template ?? notebook.template, logicalWidth: logical.width)
            }
            if case .scan(let assetID) = page.content {
                if let scanImage {
                    Image(uiImage: scanImage).resizable().scaledToFit().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    VStack(spacing: 8) { ProgressView(); Text(AssetFiles.exists(assetID) ? "Scan wird geöffnet" : "Scan wird vom Server geholt").font(.footnote).foregroundStyle(.secondary) }
                }
            }
            if let printed = page.printedText {
                // Printed by the app, such as the tasks of a mock test; she writes around it.
                VStack {
                    Text(printed).font(.system(size: 15 * displayWidth / logical.width)).foregroundStyle(.black)
                        .padding(.horizontal, displayWidth * 0.12).padding(.top, displayWidth * 0.08)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    Spacer()
                }
                .allowsHitTesting(false)
            }
            if case .pdf(let assetID, _) = page.content {
                if let pdfImage {
                    Image(uiImage: pdfImage).resizable().scaledToFit().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    VStack(spacing: 8) { ProgressView(); Text(AssetFiles.exists(assetID) ? "PDF-Seite wird geöffnet" : "PDF wird vom Server geholt").font(.footnote).foregroundStyle(.secondary) }
                }
            }
            if let heading = page.heading {
                VStack {
                    Text(heading).font(.footnote).foregroundStyle(Color(white: 0.45)).padding(.leading, displayWidth * 0.12).padding(.top, 14)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    Spacer()
                }
                .allowsHitTesting(false)
            }
            // Photos, text boxes and stickers lie under her handwriting; while they are being edited they come to the front.
            ObjectLayer(objects: model.editingObjects ? [] : objects.filter { $0.type != .audio && $0.type != .link && $0.type != .cover }, displayWidth: displayWidth, logicalSize: CGSize(width: logical.width, height: logical.height), editable: false)
                .allowsHitTesting(false)
            if let strokes {
                PencilCanvas(
                    pageID: page.id,
                    notebookID: notebook.id,
                    indexDrawing: page.content == .drawing,
                    logicalSize: CGSize(width: logical.width, height: logical.height),
                    displayWidth: displayWidth,
                    initialStrokes: strokes,
                    store: model.store,
                    onStrokeCount: onStrokeCount,
                    onNearBottom: onNearBottom,
                    onStoreFailure: { model.storeFailed() },
                    onChanged: { model.scheduleSync() },
                    handle: handle,
                    onBegan: onActive,
                    onFingerTap: { point in
                        onActive()
                        openPDFLink(at: point)
                    },
                    readOnly: !notebook.canWrite
                )
            } else {
                ProgressView()
            }
            ObjectLayer(objects: model.editingObjects ? objects : objects.filter { $0.type == .audio || $0.type == .link || $0.type == .cover }, displayWidth: displayWidth, logicalSize: CGSize(width: logical.width, height: logical.height), editable: model.editingObjects)
            // the links of an imported PDF: a finger tap on the drawing opens one (`openPDFLink`), the Pencil writes over it; here they are only
            // there for VoiceOver and take no touch (review C6)
            if case .pdf(let assetID, let index) = page.content, !model.editingObjects {
                pdfLinks(assetID: assetID, index: index)
            }
            // the selection tool of our own (PLAN-1.0 B4) lies over everything while it is on
            if model.lassoActive, strokes != nil, notebook.canWrite {
                LassoLayer(pageID: page.id, subjectID: model.subject(of: notebook)?.id, handle: handle, objects: objects, displayWidth: displayWidth, logicalSize: CGSize(width: logical.width, height: logical.height))
            }
        }
        .overlay(alignment: .bottom) { additionsBox }
        .overlay(alignment: .topLeading) { zoomFrame(logical: logical) }
        .onAppear { model.canvasHandles[page.id] = handle }
        .onDisappear { if model.canvasHandles[page.id] === handle { model.canvasHandles[page.id] = nil } }
        .overlay(alignment: .topTrailing) { solutionButton }
        .frame(width: displayWidth, height: height)
        .clipShape(RoundedRectangle(cornerRadius: 4))
        .shadow(color: .black.opacity(0.18), radius: 3, y: 1)
        .task(id: page.id) { strokes = (try? await model.store.strokes(pageID: page.id)) ?? [] }
        .task(id: ObjectsKey(pageID: page.id, revision: model.objectRevision)) { objects = (try? await model.store.objects(pageID: page.id)) ?? [] }
        // a new file arrived, or the page got another template (review C3)
        .task(id: PaperKey(assetRevision: model.assetRevision, paper: page.customPaper)) {
            if case .scan(let assetID) = page.content {
                scanImage = await Task.detached { AssetFiles.image(for: assetID) }.value
            }
            if case .pdf(let assetID, let index) = page.content {
                pdfImage = PDFPages.shared.image(assetID: assetID, pageIndex: index, width: displayWidth)
            }
            if let paper = page.customPaper {
                if paper.isPDF {
                    paperImage = PDFPages.shared.image(assetID: paper.assetID, pageIndex: paper.pageIndex, width: displayWidth)
                } else {
                    let id = paper.assetID
                    paperImage = await Task.detached { AssetFiles.image(for: id) }.value
                }
            } else {
                paperImage = nil
            }
        }
    }

    /// The links of a PDF page for VoiceOver (PLAN-1.0 C4); they take no touch, so the Pencil writes over them.
    private func pdfLinks(assetID: UUID, index: Int) -> some View {
        GeometryReader { geometry in
            ForEach(Array(PDFPages.shared.links(assetID: assetID, pageIndex: index).enumerated()), id: \.offset) { _, link in
                Color.clear
                    .frame(width: link.rect.width * geometry.size.width, height: link.rect.height * geometry.size.height)
                    .position(x: link.rect.midX * geometry.size.width, y: link.rect.midY * geometry.size.height)
                    .allowsHitTesting(false)
                    .accessibilityElement()
                    .accessibilityLabel("Link")
                    .accessibilityAddTraits(.isLink)
                    .accessibilityAction { follow(link, assetID: assetID) }
            }
        }
    }

    /// A finger tap on the page: when it hits a link of the PDF, the link is followed; a page link goes to the page of the notebook, an address only when it is http or https.
    private func openPDFLink(at point: CGPoint) {
        guard !model.editingObjects, !model.lassoActive, case .pdf(let assetID, let index) = page.content else { return }
        guard let link = PDFPages.shared.links(assetID: assetID, pageIndex: index).first(where: { $0.rect.contains(point) }) else { return }
        follow(link, assetID: assetID)
    }

    private func follow(_ link: PDFPageLink, assetID: UUID) {
        switch link.target {
        case .page(let target): model.linkRequest = LinkRequest(pdfAsset: assetID, pdfIndex: target)
        case .url(let url): if ["http", "https"].contains(url.scheme?.lowercased() ?? "") { model.linkRequest = LinkRequest(url: url) }
        }
    }

    /// The frame of the zoom window on this page: the part of the page the strip shows.
    @ViewBuilder private func zoomFrame(logical: (width: Double, height: Double)) -> some View {
        if model.zoomOn, model.zoomPageID == page.id, let frame = model.zoomFrame {
            let scale = displayWidth / logical.width
            Rectangle()
                .stroke(Brand.accent, lineWidth: 2)
                .background(Brand.accent.opacity(0.06))
                .frame(width: frame.width * scale, height: frame.height * scale)
                .offset(x: frame.x * scale, y: frame.y * scale)
                .allowsHitTesting(false)
                .accessibilityHidden(true)
        }
    }

    /// The suggestions she accepted, in a box of their own at the foot of the page.
    @ViewBuilder private var additionsBox: some View {
        if !page.additions.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Text("Ergänzungen").font(.caption.weight(.semibold)).foregroundStyle(Color(red: 0.1, green: 0.4, blue: 0.2))
                ForEach(page.additions.indices, id: \.self) { index in
                    HStack(alignment: .top) {
                        Text(page.additions[index]).font(.footnote).foregroundStyle(.black)
                        Spacer()
                        Button { Task { await model.removeAddition(at: index, from: page.id) } } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary) }.buttonStyle(.plain)
                    }
                }
            }
            .padding(10)
            .background(Color(red: 0.88, green: 0.96, blue: 0.9), in: RoundedRectangle(cornerRadius: 8))
            .padding(12)
        }
    }

    /// The solution stays hidden until she asks.
    @ViewBuilder private var solutionButton: some View {
        if let solution = page.solution {
            VStack(alignment: .trailing, spacing: 8) {
                Button(showSolution ? "Lösung verbergen" : "Lösung zeigen", systemImage: showSolution ? "eye.slash" : "eye") { showSolution.toggle() }
                    .font(.footnote).buttonStyle(.bordered).tint(.gray)
                if showSolution {
                    Text(solution).font(.footnote).foregroundStyle(.black).padding(10)
                        .background(Color(red: 1, green: 0.97, blue: 0.85), in: RoundedRectangle(cornerRadius: 8))
                        .frame(maxWidth: displayWidth * 0.7, alignment: .leading)
                }
            }
            .padding(10)
        }
    }
}

private struct ObjectsKey: Hashable {
    var pageID: UUID
    var revision: Int
}

/// What the pictures of a page are loaded again for: a file arrived from the server, or the page has another template now.
private struct PaperKey: Equatable {
    let assetRevision: Int
    let paper: CustomPaper?
}
