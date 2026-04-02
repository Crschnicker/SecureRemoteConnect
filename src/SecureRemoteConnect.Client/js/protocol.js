// Binary wire protocol - matches server MessageProtocol.cs
// All multi-byte values are little-endian

export const MSG = {
    // Server -> Client
    FULL_FRAME:     0x01,
    DIRTY_RECT:     0x02,
    CURSOR_POS:     0x03,
    MONITOR_LIST:   0x04,
    CLIPBOARD:      0x05,
    // Client -> Server
    INPUT:          0x10,
    AUTH_TOKEN:     0x11,
    MONITOR_SELECT: 0x12,
    CLIPBOARD_DATA: 0x13,
    // Both
    AUTH_RESULT:    0x20,
    PING:          0xF0
};

export const INPUT_TYPE = {
    MOUSE_MOVE:   1,
    MOUSE_DOWN:   2,
    MOUSE_UP:     3,
    KEY_DOWN:     4,
    KEY_UP:       5,
    MOUSE_SCROLL: 6
};

export function getMessageType(data) {
    return new DataView(data).getUint8(0);
}

// --- Client -> Server serialization ---

export function serializeAuthToken(token) {
    const encoder = new TextEncoder();
    const tokenBytes = encoder.encode(token);
    const buf = new ArrayBuffer(1 + tokenBytes.length);
    const view = new DataView(buf);
    view.setUint8(0, MSG.AUTH_TOKEN);
    new Uint8Array(buf, 1).set(tokenBytes);
    return buf;
}

export function serializeInput(type, x, y, button, keyCode, scrollDelta) {
    const buf = new ArrayBuffer(11);
    const view = new DataView(buf);
    view.setUint8(0, MSG.INPUT);
    view.setUint8(1, type);
    view.setUint16(2, x, true);        // little-endian
    view.setUint16(4, y, true);
    view.setUint8(6, button);
    view.setUint16(7, keyCode, true);
    view.setInt16(9, scrollDelta, true);
    return buf;
}

export function serializeMonitorSelect(monitorIndex) {
    const buf = new ArrayBuffer(2);
    const view = new DataView(buf);
    view.setUint8(0, MSG.MONITOR_SELECT);
    view.setUint8(1, monitorIndex);
    return buf;
}

export function serializeClipboardData(text) {
    const encoder = new TextEncoder();
    const textBytes = encoder.encode(text);
    const buf = new ArrayBuffer(1 + 4 + textBytes.length);
    const view = new DataView(buf);
    view.setUint8(0, MSG.CLIPBOARD_DATA);
    view.setUint32(1, textBytes.length, true);
    new Uint8Array(buf, 5).set(textBytes);
    return buf;
}

export function serializePing() {
    const buf = new ArrayBuffer(9);
    const view = new DataView(buf);
    view.setUint8(0, MSG.PING);
    // Use two 32-bit writes for the timestamp (JS doesn't have setFloat64 precision issues with integers)
    const now = performance.now();
    const ms = Math.floor(now);
    view.setUint32(1, ms & 0xFFFFFFFF, true);
    view.setUint32(5, (ms / 0x100000000) & 0xFFFFFFFF, true);
    return buf;
}

// --- Server -> Client parsing ---

export function parseFullFrame(data) {
    const view = new DataView(data);
    // Skip type byte (0)
    const width = view.getUint16(1, true);
    const height = view.getUint16(3, true);
    const jpegLen = view.getUint32(5, true);
    const jpegData = new Uint8Array(data, 9, jpegLen);
    return { width, height, jpegData };
}

export function parseDirtyRect(data) {
    const view = new DataView(data);
    const x = view.getUint16(1, true);
    const y = view.getUint16(3, true);
    const w = view.getUint16(5, true);
    const h = view.getUint16(7, true);
    const jpegLen = view.getUint32(9, true);
    const jpegData = new Uint8Array(data, 13, jpegLen);
    return { x, y, w, h, jpegData };
}

export function parseCursorPos(data) {
    const view = new DataView(data);
    return {
        x: view.getUint16(1, true),
        y: view.getUint16(3, true),
        type: view.getUint8(5)
    };
}

export function parseAuthResult(data) {
    const view = new DataView(data);
    return { success: view.getUint8(1) === 1 };
}

export function parseMonitorList(data) {
    const view = new DataView(data);
    const decoder = new TextDecoder();
    const count = view.getUint8(1);
    const monitors = [];
    let offset = 2;
    for (let i = 0; i < count; i++) {
        const width = view.getUint16(offset, true); offset += 2;
        const height = view.getUint16(offset, true); offset += 2;
        const nameLen = view.getUint8(offset); offset += 1;
        const name = decoder.decode(new Uint8Array(data, offset, nameLen)); offset += nameLen;
        monitors.push({ width, height, name });
    }
    return monitors;
}

export function parseClipboard(data) {
    const view = new DataView(data);
    const len = view.getUint32(1, true);
    const decoder = new TextDecoder();
    return decoder.decode(new Uint8Array(data, 5, len));
}

export function parsePingTimestamp(data) {
    const view = new DataView(data);
    const lo = view.getUint32(1, true);
    const hi = view.getUint32(5, true);
    return lo + hi * 0x100000000;
}
