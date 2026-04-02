using System.Buffers.Binary;

namespace SecureRemoteConnect.Agent.Input;

public enum InputType : byte
{
    MouseMove = 1,
    MouseDown = 2,
    MouseUp = 3,
    KeyDown = 4,
    KeyUp = 5,
    MouseScroll = 6
}

public struct InputMessage
{
    public InputType Type;      // 1 byte
    public ushort X;            // 2 bytes (0-65535 absolute coordinates)
    public ushort Y;            // 2 bytes
    public byte Button;         // 1 byte (0=left, 1=middle, 2=right)
    public ushort KeyCode;      // 2 bytes (JavaScript keyCode)
    public short ScrollDelta;   // 2 bytes

    /// <summary>
    /// Deserializes an InputMessage from binary data.
    /// Layout: Type(1) + X(2) + Y(2) + Button(1) + KeyCode(2) + ScrollDelta(2) = 10 bytes.
    /// All multi-byte values are little-endian.
    /// </summary>
    public static InputMessage Deserialize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10)
            throw new ArgumentException($"InputMessage requires at least 10 bytes, got {data.Length}.");

        return new InputMessage
        {
            Type = (InputType)data[0],
            X = BinaryPrimitives.ReadUInt16LittleEndian(data[1..]),
            Y = BinaryPrimitives.ReadUInt16LittleEndian(data[3..]),
            Button = data[5],
            KeyCode = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]),
            ScrollDelta = BinaryPrimitives.ReadInt16LittleEndian(data[8..])
        };
    }
}
