// 그림들을 H.264 MP4 하나로 만든다(macOS의 AVFoundation).
// 원본(SunMotion의 encoder/Encoder.cs)과 같은 입력을 받는다:
//
//   JohoSunEncoder <manifest.tsv> <출력.mp4> <가로> <세로> <초당 장수>
//
// manifest의 한 줄은 '그림 경로 <탭> 그 그림이 차지하는 프레임 수'다. 진행은 표준 출력에 한 줄씩 적는다.
// 출력 파일이 이미 있으면 덮어쓰지 않고 실패한다. 실패하면 2로 끝난다.
//
//   JohoSunEncoder --info <파일.mp4>     영상을 끝까지 읽어 프레임 수, 길이, 크기를 JSON으로 적는다
import AVFoundation
import CoreGraphics
import Foundation
import ImageIO

struct Failure: Error, CustomStringConvertible {
    let description: String
    init(_ text: String) { description = text }
}

func say(_ text: String) {
    print(text)
    fflush(stdout)
}

func encode(_ args: [String]) throws {
    guard args.count == 5, let width = Int(args[2]), let height = Int(args[3]), let fps = Int(args[4]), width > 0, height > 0, fps > 0
    else { throw Failure("manifest output width height fps") }
    let rows = try String(contentsOfFile: args[0], encoding: .utf8).split(whereSeparator: \.isNewline)
        .filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }
        .map { line -> (path: String, frames: Int) in
            let parts = line.components(separatedBy: "\t")
            guard parts.count == 2, let frames = Int(parts[1]), frames > 0 else { throw Failure("Frame count must be positive.") }
            return (parts[0], frames)
        }
    guard !rows.isEmpty else { throw Failure("manifest is empty") }
    let output = URL(fileURLWithPath: args[1])
    guard !FileManager.default.fileExists(atPath: output.path) else { throw Failure("output exists: \(output.path)") }

    let writer = try AVAssetWriter(outputURL: output, fileType: .mp4)
    let bitrate = max(1_500_000, min(20_000_000, Double(width * height * fps) * 0.3))
    let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
        AVVideoCodecKey: AVVideoCodecType.h264,
        AVVideoWidthKey: width,
        AVVideoHeightKey: height,
        AVVideoColorPropertiesKey: [
            AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
            AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
            AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
        ],
        AVVideoCompressionPropertiesKey: [
            AVVideoAverageBitRateKey: Int(bitrate),
            AVVideoExpectedSourceFrameRateKey: fps,
        ],
    ])
    input.expectsMediaDataInRealTime = false
    let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
        kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
        kCVPixelBufferWidthKey as String: width,
        kCVPixelBufferHeightKey as String: height,
    ])
    guard writer.canAdd(input) else { throw Failure("H.264 \(width)x\(height)을 만들 수 없습니다.") }
    writer.add(input)
    guard writer.startWriting() else { throw writer.error ?? Failure("영상을 시작하지 못했습니다.") }
    writer.startSession(atSourceTime: .zero)

    let total = rows.reduce(0) { $0 + $1.frames }
    var frame = 0, last = -1
    for row in rows {
        try autoreleasepool {
            guard let source = CGImageSourceCreateWithURL(URL(fileURLWithPath: row.path) as CFURL, nil),
                  let image = CGImageSourceCreateImageAtIndex(source, 0, nil) else { throw Failure("그림을 읽지 못했습니다: \(row.path)") }
            var made: CVPixelBuffer?
            guard let pool = adaptor.pixelBufferPool, CVPixelBufferPoolCreatePixelBuffer(nil, pool, &made) == kCVReturnSuccess, let buffer = made
            else { throw Failure("프레임 메모리를 얻지 못했습니다.") }
            CVPixelBufferLockBaseAddress(buffer, [])
            let space = CGColorSpace(name: CGColorSpace.sRGB)!
            let context = CGContext(data: CVPixelBufferGetBaseAddress(buffer), width: width, height: height, bitsPerComponent: 8,
                                    bytesPerRow: CVPixelBufferGetBytesPerRow(buffer), space: space,
                                    bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
            context?.interpolationQuality = .high
            context?.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            CVPixelBufferUnlockBaseAddress(buffer, [])
            guard context != nil else { throw Failure("프레임을 그리지 못했습니다.") }
            for _ in 0..<row.frames {
                while !input.isReadyForMoreMediaData {
                    if writer.status != .writing { throw writer.error ?? Failure("영상 쓰기가 중단되었습니다.") }
                    Thread.sleep(forTimeInterval: 0.002)
                }
                guard adaptor.append(buffer, withPresentationTime: CMTime(value: CMTimeValue(frame), timescale: CMTimeScale(fps)))
                else { throw writer.error ?? Failure("프레임을 쓰지 못했습니다.") }
                frame += 1
                let percent = frame * 100 / total
                if percent != last { last = percent; say("MP4 인코딩 \(percent)%") }
            }
        }
    }
    input.markAsFinished()
    writer.endSession(atSourceTime: CMTime(value: CMTimeValue(total), timescale: CMTimeScale(fps)))
    let done = DispatchSemaphore(value: 0)
    writer.finishWriting { done.signal() }
    done.wait()
    guard writer.status == .completed else { throw writer.error ?? Failure("영상을 마치지 못했습니다.") }
    say("PlaybackFrames=\(total) FPS=\(fps) Duration=\(Double(total) / Double(fps))")
    say("완료")
}

func info(_ path: String) throws {
    let asset = AVURLAsset(url: URL(fileURLWithPath: path))
    var found: (AVAssetTrack, CGSize, Float, CMTime)?
    var problem: Error?
    let ready = DispatchSemaphore(value: 0)
    Task.detached {
        do {
            if let track = try await asset.loadTracks(withMediaType: .video).first {
                let (size, rate) = try await track.load(.naturalSize, .nominalFrameRate)
                found = (track, size, rate, try await asset.load(.duration))
            }
        } catch { problem = error }
        ready.signal()
    }
    ready.wait()
    if let problem { throw problem }
    guard let (track, size, rate, duration) = found else { throw Failure("영상이 없습니다: \(path)") }
    let reader = try AVAssetReader(asset: asset)
    // 화소까지 풀어 읽는다: 열리는지를 보는 것이므로.
    let output = AVAssetReaderTrackOutput(track: track, outputSettings: [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA])
    reader.add(output)
    guard reader.startReading() else { throw reader.error ?? Failure("영상을 읽지 못했습니다.") }
    var frames = 0
    while let sample = output.copyNextSampleBuffer() { frames += CMSampleBufferGetNumSamples(sample) }
    if reader.status == .failed { throw reader.error ?? Failure("영상을 읽지 못했습니다.") }
    say("{\"frames\": \(frames), \"seconds\": \(duration.seconds), \"fps\": \(rate), \"width\": \(Int(size.width)), \"height\": \(Int(size.height))}")
}

do {
    let args = Array(CommandLine.arguments.dropFirst())
    if args.count == 2, args[0] == "--info" { try info(args[1]) } else { try encode(args) }
} catch {
    FileHandle.standardError.write("\(error)\n".data(using: .utf8)!)
    exit(2)
}
