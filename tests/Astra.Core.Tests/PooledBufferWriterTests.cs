using System.Runtime.InteropServices;

namespace Astra.Core.Tests;

public sealed class PooledBufferWriterTests
{
    [Fact]
    public void Large_frame_releases_its_storage_while_preserving_the_unfinished_next_frame()
    {
        using var buffer = new PooledBufferWriter<byte>();
        buffer.Append(new byte[128 * 1024]);
        buffer.Append("tail"u8);
        buffer.Consume(128 * 1024);
        Assert.True(buffer.WrittenSpan.SequenceEqual("tail"u8));
        Assert.True(MemoryMarshal.TryGetArray(buffer.WrittenMemory, out var tail));
        Assert.True(tail.Array!.Length <= 32 * 1024);
        buffer.Append(" end"u8);
        Assert.True(buffer.WrittenSpan.SequenceEqual("tail end"u8));
        buffer.Consume(buffer.WrittenSpan.Length);
        Assert.True(buffer.WrittenMemory.IsEmpty);
    }

    [Fact]
    public void Written_text_survives_growth_and_only_advanced_characters_are_visible()
    {
        using var buffer = new PooledBufferWriter<char>();
        buffer.Append("一二");
        var room = buffer.GetMemory(100_000);
        "三四".CopyTo(room.Span);
        buffer.Advance(2);
        Assert.Equal("一二三四", buffer.WrittenSpan.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(room.Length));
        buffer.Dispose();
        Assert.True(buffer.WrittenMemory.IsEmpty);
    }
}
