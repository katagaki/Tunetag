//
//  Exports.swift
//  PreludeBridge
//

import Foundation

// Prelude's whole interface to hosts that aren't written in Swift: a C ABI with no dependencies.
//
// The host passes a UTF-8 JSON request, and optionally bytes such as album art, to `tunetag_call`.
// The response is JSON, plus optional bytes, in memory the host releases with `tunetag_free`.
// Calls keep no state between them, so they can be made from several threads at once.

@_cdecl("tunetag_free")
public func tunetagFree(_ pointer: UnsafeMutableRawPointer?) {
    pointer?.deallocate()
}

/// Handles one request. Returns 0; failures are reported inside the response.
@_cdecl("tunetag_call")
public func tunetagCall(
    _ request: UnsafeRawPointer, _ requestLength: Int32, _ input: UnsafeRawPointer?, _ inputLength: Int32,
    _ response: UnsafeMutablePointer<UnsafeMutableRawPointer?>, _ responseLength: UnsafeMutablePointer<Int32>,
    _ payload: UnsafeMutablePointer<UnsafeMutableRawPointer?>, _ payloadLength: UnsafeMutablePointer<Int32>
) -> Int32 {
    let requestData = Data(bytes: request, count: Int(requestLength))
    let inputData = input.map { Data(bytes: $0, count: Int(inputLength)) }
    let (json, output) = Bridge.handle(requestData, payload: inputData)
    response.pointee = copy(json)
    responseLength.pointee = Int32(json.count)
    payload.pointee = output.map(copy)
    payloadLength.pointee = Int32(output?.count ?? 0)
    return 0
}

private func copy(_ data: Data) -> UnsafeMutableRawPointer {
    let pointer = UnsafeMutableRawPointer.allocate(byteCount: max(data.count, 1), alignment: 8)
    data.copyBytes(to: pointer.assumingMemoryBound(to: UInt8.self), count: data.count)
    return pointer
}
