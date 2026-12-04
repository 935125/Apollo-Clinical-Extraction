using System.Buffers;
using System.Text;

namespace Apollo.Backend.Workspace;

public static class OpNumberContract
{
    // PostgreSQL varchar length is measured in characters, not UTF-16 code units. Never parse OP numbers as integers.
    public static bool IsValid(string? value)
    {
        if(string.IsNullOrWhiteSpace(value) || value.Contains('\0'))return false;
        var remaining=value.AsSpan();int characters=0;
        while(!remaining.IsEmpty)
        {
            if(Rune.DecodeFromUtf16(remaining,out _,out int consumed)!=OperationStatus.Done || ++characters>50)return false;
            remaining=remaining[consumed..];
        }
        return true;
    }
}
