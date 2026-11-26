import AVFoundation
import Flutter
import NaturalLanguage
import Speech
import SQLite3
import SwiftUI
import Translation
import UIKit

enum SpeechEngine: String {
  case speech, dictation, legacy
  case unavailable = "none"
}

enum OfflineError: Error {
  case missing(String)
  case convert
  case micDenied
  case unsupported
}

final class OfflineEngine {
  static let pcm16k = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: 16000, channels: 1, interleaved: true)!
  static let float16k = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: 16000, channels: 1, interleaved: false)!
  static var phrasebookURL: URL {
    let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
    try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    return dir.appendingPathComponent("phrasebook.db")
  }

  private let channel: FlutterMethodChannel
  private let synth = AVSpeechSynthesizer()
  private let engine = AVAudioEngine()
  private let player = AVAudioPlayerNode()
  private var recorded: [AVAudioPCMBuffer] = []
  private let recordedLock = NSLock()
  private var db: OpaquePointer?
  private var recording = false
  private var playing = false

  init(messenger: FlutterBinaryMessenger) {
    channel = FlutterMethodChannel(name: "robot/offline", binaryMessenger: messenger)
    channel.setMethodCallHandler { [weak self] call, result in
      guard let self else { return }
      Task { @MainActor in await self.handle(call, result) }
    }
  }

  @MainActor
  private func handle(_ call: FlutterMethodCall, _ result: @escaping FlutterResult) async {
    let args = call.arguments as? [String: Any] ?? [:]
    do {
      switch call.method {
      case "status":
        result(await status())
      case "install":
        try await install(args["what"] as? String ?? "")
        result(nil)
      case "transcribe":
        let data = (args["pcm"] as? FlutterStandardTypedData)?.data ?? Data()
        let langs = args["langs"] as? [String] ?? ["vi", "en"]
        let (text, lang) = try await transcribe(data, langs)
        result(["text": text, "lang": lang])
      case "translate":
        result(try await translate(args["text"] as? String ?? "", args["from"] as? String ?? "vi", args["to"] as? String ?? "en"))
      case "speak":
        result(FlutterStandardTypedData(bytes: try await speak(args["text"] as? String ?? "", args["lang"] as? String ?? "en")))
      case "lookup":
        result(lookup(args["norm"] as? String ?? "", args["src"] as? String ?? "vi"))
      case "phrasebookPath":
        result(Self.phrasebookURL.path)
      case "phrasebookCount":
        result(phrasebookCount())
      case "keepAwake":
        UIApplication.shared.isIdleTimerDisabled = args["on"] as? Bool ?? false
        result(nil)
      case "recordStart":
        try await startRecording()
        result(nil)
      case "recordStop":
        result(FlutterStandardTypedData(bytes: try stopRecording()))
      case "play":
        try await play((args["pcm"] as? FlutterStandardTypedData)?.data ?? Data())
        result(nil)
      default:
        result(FlutterMethodNotImplemented)
      }
    } catch OfflineError.missing(let what) {
      result(FlutterError(code: "missing", message: what, details: nil))
    } catch {
      result(FlutterError(code: "offline", message: "\(error)", details: nil))
    }
  }

  static func locale(_ lang: String) -> Locale { Locale(identifier: lang == "vi" ? "vi-VN" : "en-US") }

  private func status() async -> [String: Any] {
    if SFSpeechRecognizer.authorizationStatus() == .notDetermined {
      await withCheckedContinuation { cont in SFSpeechRecognizer.requestAuthorization { _ in cont.resume() } }
    }
    var out: [String: Any] = ["translation": await translationStatus()]
    for lang in ["vi", "en"] {
      let (engine, state) = await Self.speechStatus(lang)
      out["speech_\(lang)"] = state
      out["speech_\(lang)_engine"] = engine.rawValue
      out["voice_\(lang)"] = AVSpeechSynthesisVoice.speechVoices().contains { $0.language.hasPrefix(lang) }
    }
    return out
  }

  static func legacyOnDevice(_ lang: String) -> Bool {
    SFSpeechRecognizer(locale: locale(lang))?.supportsOnDeviceRecognition == true
  }

  static func speechStatus(_ lang: String) async -> (SpeechEngine, String) {
    var pending: SpeechEngine?
    if #available(iOS 26, *) {
      if await SpeechTranscriber.supportedLocale(equivalentTo: locale(lang)) != nil {
        let state = await assetStatus([transcriber(lang)])
        if state == "installed" { return (.speech, state) }
        if state == "supported" { pending = .speech }
      }
      if pending == nil, await DictationTranscriber.supportedLocale(equivalentTo: locale(lang)) != nil {
        let state = await assetStatus([dictation(lang)])
        if state == "installed" { return (.dictation, state) }
        if state == "supported" { pending = .dictation }
      }
    }
    if legacyOnDevice(lang) { return (.legacy, "installed") }
    if let pending { return (pending, "supported") }
    return (.unavailable, "unsupported")
  }

  @available(iOS 26, *)
  static func assetStatus(_ modules: [any SpeechModule]) async -> String {
    switch await AssetInventory.status(forModules: modules) {
    case .installed: return "installed"
    case .unsupported: return "unsupported"
    default: return "supported"
    }
  }

  private func translationStatus() async -> String {
    guard #available(iOS 26, *) else { return "unsupported" }
    let availability = LanguageAvailability()
    let vi = Locale.Language(identifier: "vi")
    let en = Locale.Language(identifier: "en")
    let a = await availability.status(from: vi, to: en)
    let b = await availability.status(from: en, to: vi)
    if a == .unsupported || b == .unsupported { return "unsupported" }
    return a == .installed && b == .installed ? "installed" : "supported"
  }

  @available(iOS 26, *)
  static func transcriber(_ lang: String) -> SpeechTranscriber {
    SpeechTranscriber(locale: locale(lang), transcriptionOptions: [], reportingOptions: [], attributeOptions: [.transcriptionConfidence])
  }

  @available(iOS 26, *)
  static func dictation(_ lang: String) -> DictationTranscriber {
    DictationTranscriber(locale: locale(lang), preset: .shortDictation)
  }

  @MainActor
  private func install(_ what: String) async throws {
    guard #available(iOS 26, *) else { throw OfflineError.unsupported }
    if what == "speech" {
      for lang in ["vi", "en"] {
        let modules: [any SpeechModule]
        switch await Self.speechStatus(lang).0 {
        case .speech: modules = [Self.transcriber(lang)]
        case .dictation: modules = [Self.dictation(lang)]
        default: continue
        }
        if let request = try await AssetInventory.assetInstallationRequest(supporting: modules) {
          try await request.downloadAndInstall()
        }
      }
      return
    }
    guard var root = UIApplication.shared.connectedScenes.compactMap({ ($0 as? UIWindowScene)?.keyWindow }).first?.rootViewController else {
      throw OfflineError.unsupported
    }
    while let presented = root.presentedViewController { root = presented }
    try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
      weak var host: UIViewController?
      var resumed = false
      var presented = false
      var finished = false
      var outcome: Error?
      func complete() {
        let finish = {
          if let outcome { cont.resume(throwing: outcome) } else { cont.resume() }
        }
        if let host {
          host.dismiss(animated: true, completion: finish)
        } else {
          finish()
        }
      }
      let view = TranslationInstallView { error in
        guard !resumed else { return }
        resumed = true
        outcome = error
        finished = true
        if presented { complete() }
      }
      let controller = UIHostingController(rootView: view)
      controller.isModalInPresentation = true
      host = controller
      root.present(controller, animated: true) {
        presented = true
        if finished { complete() }
      }
    }
  }

  private func transcribe(_ data: Data, _ langs: [String]) async throws -> (String, String) {
    guard #available(iOS 26, *) else { throw OfflineError.unsupported }
    let pcm = try Self.buffer(data)
    var engines: [String: SpeechEngine] = [:]
    for lang in langs {
      let (engine, state) = await Self.speechStatus(lang)
      switch state {
      case "installed": engines[lang] = engine
      case "supported": throw OfflineError.missing("speech-\(lang)")
      default: throw OfflineError.unsupported
      }
    }
    let comparable = Set(engines.values).count == 1 && engines.values.first != .dictation
    let results = try await withThrowingTaskGroup(of: (String, String, Double).self) { group in
      for lang in langs {
        let engine = engines[lang] ?? .unavailable
        group.addTask { let (t, c) = try await Self.transcribeOne(pcm, lang, engine); return (lang, t, c) }
      }
      var all: [(String, String, Double)] = []
      for try await r in group { all.append(r) }
      return all
    }
    let spoken = results.filter { !$0.1.isEmpty }.sorted { $0.2 > $1.2 }
    guard let best = spoken.first else { return ("", langs[0]) }
    if spoken.count == 1 || (comparable && best.2 - spoken[1].2 >= 0.1) { return (best.1, best.0) }
    let picked = spoken.max { Self.languageScore($0.1, $0.0) < Self.languageScore($1.1, $1.0) }!
    return (picked.1, picked.0)
  }

  static func languageScore(_ text: String, _ lang: String) -> Double {
    let recognizer = NLLanguageRecognizer()
    recognizer.languageConstraints = [.vietnamese, .english]
    recognizer.processString(text)
    return recognizer.languageHypotheses(withMaximum: 2)[lang == "vi" ? .vietnamese : .english] ?? 0
  }

  @available(iOS 26, *)
  static func transcribeOne(_ pcm: AVAudioPCMBuffer, _ lang: String, _ engine: SpeechEngine) async throws -> (String, Double) {
    switch engine {
    case .speech: return try await transcribeSpeech(pcm, lang)
    case .dictation: return try await transcribeDictation(pcm, lang)
    case .legacy: return try await transcribeLegacy(pcm, lang)
    case .unavailable: throw OfflineError.unsupported
    }
  }

  static func append(_ text: inout String, _ segment: String) {
    if let last = text.last, let first = segment.first, !last.isWhitespace, !first.isWhitespace {
      text += " "
    }
    text += segment
  }

  @available(iOS 26, *)
  static func transcribeSpeech(_ pcm: AVAudioPCMBuffer, _ lang: String) async throws -> (String, Double) {
    let module = transcriber(lang)
    let collect = Task { () async throws -> (String, Double) in
      var text = ""
      var sum = 0.0
      var n = 0
      for try await r in module.results {
        append(&text, String(r.text.characters))
        for run in r.text.runs {
          if let c = run.transcriptionConfidence {
            sum += c
            n += 1
          }
        }
      }
      return (text.trimmingCharacters(in: .whitespacesAndNewlines), n == 0 ? 0 : sum / Double(n))
    }
    return try await analyze(pcm, module, collect)
  }

  @available(iOS 26, *)
  static func transcribeDictation(_ pcm: AVAudioPCMBuffer, _ lang: String) async throws -> (String, Double) {
    let module = dictation(lang)
    let collect = Task { () async throws -> (String, Double) in
      var text = ""
      for try await r in module.results {
        append(&text, String(r.text.characters))
      }
      return (text.trimmingCharacters(in: .whitespacesAndNewlines), 0)
    }
    return try await analyze(pcm, module, collect)
  }

  @available(iOS 26, *)
  static func analyze(_ pcm: AVAudioPCMBuffer, _ module: any SpeechModule, _ collect: Task<(String, Double), Error>) async throws -> (String, Double) {
    let input: AVAudioPCMBuffer
    if let format = await SpeechAnalyzer.bestAvailableAudioFormat(compatibleWith: [module]) {
      input = try convert(pcm, to: format)
    } else {
      input = pcm
    }
    let analyzer = SpeechAnalyzer(modules: [module])
    let (stream, cont) = AsyncStream<AnalyzerInput>.makeStream()
    cont.yield(AnalyzerInput(buffer: input))
    cont.finish()
    do {
      try await analyzer.start(inputSequence: stream)
      try await analyzer.finalizeAndFinishThroughEndOfInput()
    } catch {
      collect.cancel()
      throw error
    }
    return try await collect.value
  }

  static func transcribeLegacy(_ pcm: AVAudioPCMBuffer, _ lang: String) async throws -> (String, Double) {
    guard let recognizer = SFSpeechRecognizer(locale: locale(lang)), recognizer.isAvailable else {
      throw OfflineError.unsupported
    }
    let request = SFSpeechAudioBufferRecognitionRequest()
    request.requiresOnDeviceRecognition = true
    request.shouldReportPartialResults = false
    request.append(try convert(pcm, to: float16k))
    request.endAudio()
    return await withCheckedContinuation { (cont: CheckedContinuation<(String, Double), Never>) in
      var done = false
      _ = recognizer.recognitionTask(with: request) { result, error in
        guard !done else { return }
        if let result, result.isFinal {
          done = true
          let segments = result.bestTranscription.segments
          let conf = segments.isEmpty ? 0 : segments.map { Double($0.confidence) }.reduce(0, +) / Double(segments.count)
          cont.resume(returning: (result.bestTranscription.formattedString, conf))
        } else if error != nil {
          done = true
          cont.resume(returning: ("", 0))
        }
      }
    }
  }

  private func translate(_ text: String, _ from: String, _ to: String) async throws -> String {
    guard #available(iOS 26, *) else { throw OfflineError.unsupported }
    let source = Locale.Language(identifier: from)
    let target = Locale.Language(identifier: to)
    guard await LanguageAvailability().status(from: source, to: target) == .installed else {
      throw OfflineError.missing("translation")
    }
    let session = TranslationSession(installedSource: source, target: target)
    return try await session.translate(text).targetText
  }

  private func speak(_ text: String, _ lang: String) async throws -> Data {
    if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return Data() }
    let utterance = AVSpeechUtterance(string: text)
    utterance.voice = AVSpeechSynthesisVoice(language: lang == "vi" ? "vi-VN" : "en-US")
    let source: AVAudioPCMBuffer? = await withCheckedContinuation { cont in
      var parts: [AVAudioPCMBuffer] = []
      var done = false
      synth.write(utterance) { buffer in
        guard !done, let pcm = buffer as? AVAudioPCMBuffer else { return }
        if pcm.frameLength == 0 {
          done = true
          cont.resume(returning: Self.concat(parts))
        } else if let copy = Self.concat([pcm]) {
          parts.append(copy)
        }
      }
    }
    guard let source else { return Data() }
    return Self.int16Data(try Self.convert(source, to: Self.pcm16k))
  }

  private func openDb() -> OpaquePointer? {
    if let db { return db }
    guard FileManager.default.fileExists(atPath: Self.phrasebookURL.path) else { return nil }
    var handle: OpaquePointer?
    if sqlite3_open_v2(Self.phrasebookURL.path, &handle, SQLITE_OPEN_READONLY, nil) == SQLITE_OK {
      db = handle
    } else {
      sqlite3_close(handle)
    }
    return db
  }

  private func lookup(_ norm: String, _ src: String) -> String? {
    guard src == "vi" || src == "en", !norm.isEmpty, let db = openDb() else { return nil }
    let dst = src == "vi" ? "en" : "vi"
    var stmt: OpaquePointer?
    guard sqlite3_prepare_v2(db, "SELECT \(dst) FROM phrases WHERE \(src)_norm = ? ORDER BY weight DESC LIMIT 1", -1, &stmt, nil) == SQLITE_OK else { return nil }
    defer { sqlite3_finalize(stmt) }
    let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
    sqlite3_bind_text(stmt, 1, norm, -1, transient)
    guard sqlite3_step(stmt) == SQLITE_ROW, let c = sqlite3_column_text(stmt, 0) else { return nil }
    return String(cString: c)
  }

  private func phrasebookCount() -> Int {
    if let open = self.db { sqlite3_close(open) }
    self.db = nil
    guard let handle = openDb() else { return 0 }
    var stmt: OpaquePointer?
    guard sqlite3_prepare_v2(handle, "SELECT COUNT(*) FROM phrases", -1, &stmt, nil) == SQLITE_OK else { return 0 }
    defer { sqlite3_finalize(stmt) }
    return sqlite3_step(stmt) == SQLITE_ROW ? Int(sqlite3_column_int64(stmt, 0)) : 0
  }

  private func activateSession() throws {
    let session = AVAudioSession.sharedInstance()
    try session.setCategory(.playAndRecord, mode: .default, options: [.defaultToSpeaker])
    try session.setActive(true)
  }

  private func releaseAudio() {
    if player.engine != nil { player.stop() }
    engine.stop()
    try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
  }

  @MainActor
  private func startRecording() async throws {
    let granted = await withCheckedContinuation { (cont: CheckedContinuation<Bool, Never>) in
      AVAudioSession.sharedInstance().requestRecordPermission { cont.resume(returning: $0) }
    }
    guard granted else { throw OfflineError.micDenied }
    try activateSession()
    recordedLock.lock()
    recorded = []
    recordedLock.unlock()
    let input = engine.inputNode
    input.removeTap(onBus: 0)
    input.installTap(onBus: 0, bufferSize: 4096, format: input.outputFormat(forBus: 0)) { [weak self] buffer, _ in
      guard let self, let copy = Self.concat([buffer]) else { return }
      self.recordedLock.lock()
      self.recorded.append(copy)
      self.recordedLock.unlock()
    }
    engine.prepare()
    try engine.start()
    recording = true
  }

  private func stopRecording() throws -> Data {
    engine.inputNode.removeTap(onBus: 0)
    recording = false
    if !playing { releaseAudio() }
    let buffers: [AVAudioPCMBuffer] = {
      recordedLock.lock()
      defer { recordedLock.unlock() }
      let taken = recorded
      recorded = []
      return taken
    }()
    guard let all = Self.concat(buffers) else { return Data() }
    return Self.int16Data(try Self.convert(all, to: Self.pcm16k))
  }

  @MainActor
  private func play(_ data: Data) async throws {
    let buffer = try Self.convert(try Self.buffer(data), to: Self.float16k)
    playing = true
    defer {
      playing = false
      if !recording { releaseAudio() }
    }
    try activateSession()
    if player.engine == nil {
      engine.attach(player)
      engine.connect(player, to: engine.mainMixerNode, format: Self.float16k)
    }
    if !engine.isRunning { try engine.start() }
    let gate = NSLock()
    var resumed = false
    await withCheckedContinuation { (cont: CheckedContinuation<Void, Never>) in
      player.scheduleBuffer(buffer, completionCallbackType: .dataPlayedBack) { _ in
        let first: Bool = {
          gate.lock()
          defer { gate.unlock() }
          if resumed { return false }
          resumed = true
          return true
        }()
        if first { cont.resume() }
      }
      player.play()
    }
  }

  static func buffer(_ data: Data) throws -> AVAudioPCMBuffer {
    let frames = AVAudioFrameCount(data.count / 2)
    guard let buffer = AVAudioPCMBuffer(pcmFormat: pcm16k, frameCapacity: max(frames, 1)) else { throw OfflineError.convert }
    buffer.frameLength = frames
    if frames > 0 {
      data.withUnsafeBytes { raw in
        if let base = raw.baseAddress { memcpy(buffer.int16ChannelData![0], base, Int(frames) * 2) }
      }
    }
    return buffer
  }

  static func int16Data(_ buffer: AVAudioPCMBuffer) -> Data {
    guard let channel = buffer.int16ChannelData else { return Data() }
    return Data(bytes: channel[0], count: Int(buffer.frameLength) * 2)
  }

  static func concat(_ buffers: [AVAudioPCMBuffer]) -> AVAudioPCMBuffer? {
    guard let format = buffers.first?.format else { return nil }
    let total = buffers.reduce(AVAudioFrameCount(0)) { $0 + $1.frameLength }
    guard let out = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: max(total, 1)) else { return nil }
    let bytesPerFrame = Int(format.streamDescription.pointee.mBytesPerFrame)
    let dst = UnsafeMutableAudioBufferListPointer(out.mutableAudioBufferList)
    var offset = 0
    for b in buffers {
      let src = UnsafeMutableAudioBufferListPointer(b.mutableAudioBufferList)
      for i in 0..<min(src.count, dst.count) {
        if let to = dst[i].mData, let from = src[i].mData {
          memcpy(to.advanced(by: offset * bytesPerFrame), from, Int(b.frameLength) * bytesPerFrame)
        }
      }
      offset += Int(b.frameLength)
    }
    out.frameLength = AVAudioFrameCount(offset)
    return out
  }

  static func convert(_ buffer: AVAudioPCMBuffer, to format: AVAudioFormat) throws -> AVAudioPCMBuffer {
    if buffer.format == format { return buffer }
    guard let converter = AVAudioConverter(from: buffer.format, to: format) else { throw OfflineError.convert }
    let capacity = AVAudioFrameCount(Double(buffer.frameLength) * format.sampleRate / buffer.format.sampleRate) + 1024
    guard let out = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: capacity) else { throw OfflineError.convert }
    var fed = false
    var error: NSError?
    converter.convert(to: out, error: &error) { _, status in
      if fed {
        status.pointee = .endOfStream
        return nil
      }
      fed = true
      status.pointee = .haveData
      return buffer
    }
    if let error { throw error }
    return out
  }
}

@available(iOS 26, *)
struct TranslationInstallView: View {
  let onDone: (Error?) -> Void
  @State private var config: TranslationSession.Configuration? = TranslationSession.Configuration(
    source: Locale.Language(identifier: "vi"), target: Locale.Language(identifier: "en"))

  var body: some View {
    VStack(spacing: 16) {
      ProgressView()
      Text("Đang tải gói dịch Việt – Anh…")
    }
    .translationTask(config) { session in
      do {
        try await session.prepareTranslation()
        onDone(nil)
      } catch {
        onDone(error)
      }
    }
  }
}
