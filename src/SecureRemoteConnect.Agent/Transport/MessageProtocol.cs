using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using SecureRemoteConnect.Agent.Input;

namespace SecureRemoteConnect.Agent.Transport;

/// <summary>
/// Describes a connected monitor's dimensions and name.
/// </summary>
public record MonitorInfo(int Width, int Height, string Name);

/// <summary>
/// Binary wire protocol for all WebSocket messages between server and client.
/// All multi-byte values use little-endian encoding via BinaryPrimitives.
/// </summary>
public static class MessageProtocol
{
    #region Message Type Constants

    // Server -> Client
    public const byte MSG_FULL_FRAME = 0x01;
    public const byte MSG_DIRTY_RECT = 0x02;
    public const byte MSG_CURSOR_POS = 0x03;
    public const byte MSG_MONITOR_LIST = 0x04;
    public const byte MSG_CLIPBOARD = 0x05;
    public const byte MSG_AUTH_RESULT = 0x20;

    // Client -> Server
    public const byte MSG_INPUT = 0x10;
    public const byte MSG_AUTH_TOKEN = 0x11;
    public const byte MSG_MONITOR_SELECT = 0x12;
    public const byte MSG_CLIPBOARD_DATA = 0x13;

    // Bidirectional
    public const byte MSG_PING = 0xF0;

    #endregion

    #region Serialization (Server -> Client)

    /// <summary>
    /// Serializes a full frame: 1B type + 2B width + 2B height + 4B jpegLen + JPEG bytes.
    /// </summary>
    public static byte[] SerializeFullFrame(int width, int height, byte[] jpegData)
    {
        int totalLen = 1 + 2 + 2 + 4 + jpegData.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(totalLen);
        try
        {
            var span = buffer.AsSpan(0, totalLen);
            span[0] = MSG_FULL_FRAME;
            BinaryPrimitives.WriteUInt16LittleEndian(span[1..], (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(span[3..], (ushort)height);
            BinaryPrimitives.WriteInt32LittleEndian(span[5..], jpegData.Length);
            jpegData.CopyTo(span[9..]);

            // Return an exact-sized copy
            return span.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Serializes a dirty rect: 1B type + 2B x + 2B y + 2B w + 2B h + 4B jpegLen + JPEG bytes.
    /// </summary>
    public static byte[] SerializeDirtyRect(int x, int y, int w, int h, byte[] jpegData)
    {
        int totalLen = 1 + 2 + 2 + 2 + 2 + 4 + jpegData.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(totalLen);
        try
        {
            var span = buffer.AsSpan(0, totalLen);
            span[0] = MSG_DIRTY_RECT;
            BinaryPrimitives.WriteUInt16LittleEndian(span[1..], (ushort)x);
            BinaryPrimitives.WriteUInt16LittleEndian(span[3..], (ushort)y);
            BinaryPrimitives.WriteUInt16LittleEndian(span[5..], (ushort)w);
            BinaryPrimitives.WriteUInt16LittleEndian(span[7..], (ushort)h);
            BinaryPrimitives.WriteInt32LittleEndian(span[9..], jpegData.Length);
            jpegData.CopyTo(span[13..]);

            return span.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Serializes cursor position: 1B type + 2B x + 2B y + 1B cursorType.
    /// </summary>
    public static byte[] SerializeCursorPosition(int x, int y, byte cursorType)
    {
        byte[] buffer = new byte[6];
        buffer[0] = MSG_CURSOR_POS;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(1), (ushort)x);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(3), (ushort)y);
        buffer[5] = cursorType;
        return buffer;
    }

    /// <summary>
    /// Serializes auth result: 1B type + 1B success (1=success, 0=failure).
    /// </summary>
    public static byte[] SerializeAuthResult(bool success)
    {
        return [MSG_AUTH_RESULT, success ? (byte)1 : (byte)0];
    }

    /// <summary>
    /// Serializes a monitor list: 1B type + 1B count + (count * (2B width + 2B height + 1B nameLen + nameBytes)).
    /// </summary>
    public static byte[] SerializeMonitorList(List<MonitorInfo> monitors)
    {
        // Calculate total size
        int totalLen = 1 + 1; // type + count
        foreach (var mon in monitors)
        {
            int nameBytes = Encoding.UTF8.GetByteCount(mon.Name);
            totalLen += 2 + 2 + 1 + nameBytes; // width + height + nameLen + name
        }

        byte[] buffer = new byte[totalLen];
        var span = buffer.AsSpan();
        span[0] = MSG_MONITOR_LIST;
        span[1] = (byte)monitors.Count;

        int offset = 2;
        foreach (var mon in monitors)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span[offset..], (ushort)mon.Width);
            offset += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span[offset..], (ushort)mon.Height);
            offset += 2;

            int nameLen = Encoding.UTF8.GetBytes(mon.Name, span[(offset + 1)..]);
            span[offset] = (byte)nameLen;
            offset += 1 + nameLen;
        }

        return buffer;
    }

    /// <summary>
    /// Serializes clipboard text: 1B type + 4B len + UTF8 bytes.
    /// </summary>
    public static byte[] SerializeClipboard(string text)
    {
        int textByteCount = Encoding.UTF8.GetByteCount(text);
        byte[] buffer = new byte[1 + 4 + textByteCount];
        buffer[0] = MSG_CLIPBOARD;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), textByteCount);
        Encoding.UTF8.GetBytes(text, buffer.AsSpan(5));
        return buffer;
    }

    /// <summary>
    /// Serializes a ping: 1B type + 8B timestamp.
    /// </summary>
    public static byte[] SerializePing(long timestamp)
    {
        byte[] buffer = new byte[9];
        buffer[0] = MSG_PING;
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(1), timestamp);
        return buffer;
    }

    #endregion

    #region Parsing (Client -> Server & Bidirectional)

    /// <summary>
    /// Returns the message type byte (first byte of data).
    /// </summary>
    public static byte ParseMessageType(ReadOnlySpan<byte> data)
    {
        if (data.Length < 1)
            throw new ArgumentException("Message data is empty.");

        return data[0];
    }

    /// <summary>
    /// Parses an AUTH_TOKEN message: skips the 1B type, returns the remainder as a UTF-8 string.
    /// </summary>
    public static string ParseAuthToken(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            throw new ArgumentException("AUTH_TOKEN message too short.");

        return Encoding.UTF8.GetString(data[1..]);
    }

    /// <summary>
    /// Parses an INPUT message: skips the 1B type, deserializes the remaining 10 bytes as InputMessage.
    /// </summary>
    public static InputMessage ParseInputMessage(ReadOnlySpan<byte> data)
    {
        if (data.Length < 11) // 1 type + 10 input
            throw new ArgumentException($"INPUT message too short: expected at least 11 bytes, got {data.Length}.");

        return InputMessage.Deserialize(data[1..]);
    }

    /// <summary>
    /// Parses a MONITOR_SELECT message: returns the monitor index byte.
    /// </summary>
    public static byte ParseMonitorSelect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            throw new ArgumentException("MONITOR_SELECT message too short.");

        return data[1];
    }

    /// <summary>
    /// Parses a CLIPBOARD_DATA message: 1B type + 4B len + UTF8 bytes.
    /// </summary>
    public static string ParseClipboardData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 5)
            throw new ArgumentException("CLIPBOARD_DATA message too short.");

        int len = BinaryPrimitives.ReadInt32LittleEndian(data[1..]);

        if (data.Length < 5 + len)
            throw new ArgumentException($"CLIPBOARD_DATA message truncated: expected {5 + len} bytes, got {data.Length}.");

        return Encoding.UTF8.GetString(data.Slice(5, len));
    }

    /// <summary>
    /// Parses a PING message: returns the 8-byte timestamp.
    /// </summary>
    public static long ParsePingTimestamp(ReadOnlySpan<byte> data)
    {
        if (data.Length < 9)
            throw new ArgumentException("PING message too short.");

        return BinaryPrimitives.ReadInt64LittleEndian(data[1..]);
    }

    #endregion
}
