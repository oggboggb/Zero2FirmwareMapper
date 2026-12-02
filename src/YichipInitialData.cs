using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class YichipInitialData
{
    // The boot routine expands this section into RAM at 0x20000. Each of the
    // factory keyboard report entries has one key byte at offset 6 of a 12-byte record.
    private const int InitializedLength = 0x78c;
    private const int FirstKey = 0x202;
    private const int RecordLength = 12;

    private sealed class Packet
    {
        public int ControlStart, LiteralInput, OutputStart, Literals, CopiedBytes, Distance;
    }

    public static void Patch(byte[] section, int offset, KeyBinding[] bindings)
    {
        var original = new byte[InitializedLength];
        var packets = new List<Packet>();
        int encodedEnd = Expand(section, offset, original, packets);
        for (int i = encodedEnd; i < section.Length; i++)
        {
            if (section[i] != 0)
                throw new InvalidDataException("Expected padding after the Yichip initialization data.");
        }

        var modified = (byte[])original.Clone();
        for (int i = 0; i < bindings.Length; i++)
        {
            int index = FirstKey + i * RecordLength;
            if (modified[index] != KeyboardLayout.Factory[i])
                throw new InvalidDataException("The initialized keyboard table does not match.");
            modified[index] = bindings[i].Usage;
        }

        var encoded = new List<byte>(encodedEnd - offset);
        foreach (Packet packet in packets)
        {
            int copiedStart = packet.OutputStart + packet.Literals;
            int copiedEnd = copiedStart + packet.CopiedBytes;

            // Keep the original packet when the copy still produces the desired bytes.
            bool copyMatches = true;
            for (int i = copiedStart; i < copiedEnd; i++)
            {
                byte copied = packet.Distance == 0 ? (byte)0 : modified[i - packet.Distance];
                copyMatches &= copied == modified[i];
            }
            if (copyMatches)
            {
                Append(encoded, section, packet.ControlStart, packet.LiteralInput - packet.ControlStart);
                Append(encoded, modified, packet.OutputStart, packet.Literals);
                if (packet.Distance != 0)
                    encoded.Add((byte)packet.Distance);
            }
            else
            {
                WriteLiterals(encoded, modified, packet.OutputStart, copiedEnd);
            }
        }

        if (encoded.Count > section.Length - offset)
            throw new InvalidDataException("The modified initialization data does not fit in its section.");
        Array.Clear(section, offset, section.Length - offset);
        encoded.CopyTo(section, offset);
        var verified = new byte[InitializedLength];
        if (Expand(section, offset, verified, null) != offset + encoded.Count || !modified.SequenceEqual(verified))
            throw new InvalidDataException("The modified initialization data failed verification.");
    }

    private static int Expand(byte[] input, int source, byte[] output, List<Packet> packets)
    {
        int destination = 0;
        while (destination < output.Length)
        {
            int controlStart = source;
            byte control = Read(input, ref source);
            int literals = control & 7;
            if (literals == 0)
                literals = Read(input, ref source);
            literals--;
            int copied = control >> 4;
            if (copied == 0)
                copied = Read(input, ref source);
            bool backReference = (control & 8) != 0;
            if (backReference)
                copied += 2;
            if (literals < 0 || literals + copied == 0 || literals + copied > output.Length - destination ||
                literals > input.Length - source)
                throw new InvalidDataException("Invalid Yichip initialization packet.");

            var packet = new Packet
            {
                ControlStart = controlStart,
                LiteralInput = source,
                OutputStart = destination,
                Literals = literals,
                CopiedBytes = copied
            };
            Array.Copy(input, source, output, destination, literals);
            source += literals;
            destination += literals;
            if (backReference)
            {
                packet.Distance = Read(input, ref source);
                if (packet.Distance == 0 || packet.Distance > destination)
                    throw new InvalidDataException("Invalid Yichip initialization back reference.");
                for (int i = 0; i < copied; i++, destination++)
                    output[destination] = output[destination - packet.Distance];
            }
            else
            {
                destination += copied;
            }
            if (packets != null)
                packets.Add(packet);
        }
        return source;
    }

    private static byte Read(byte[] input, ref int cursor)
    {
        if (cursor >= input.Length)
            throw new InvalidDataException("Truncated Yichip initialization data.");
        return input[cursor++];
    }

    private static void WriteLiterals(List<byte> encoded, byte[] bytes, int start, int end)
    {
        while (start < end)
        {
            int count = Math.Min(254, end - start);
            encoded.Add((byte)(count <= 6 ? count + 1 : 0));
            if (count > 6)
                encoded.Add((byte)(count + 1));
            encoded.Add(0); // Zero bytes after the literal run.
            Append(encoded, bytes, start, count);
            start += count;
        }
    }

    private static void Append(List<byte> buffer, byte[] bytes, int start, int count)
    {
        for (int i = start; i < start + count; i++)
            buffer.Add(bytes[i]);
    }
}
