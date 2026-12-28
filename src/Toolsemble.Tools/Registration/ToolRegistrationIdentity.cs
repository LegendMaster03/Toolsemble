namespace Toolsemble.Tools;

/// <summary>Common format for stable registration keys and public application slugs.</summary>
public static class ToolRegistrationIdentity
{
    public static bool IsValidSegment(string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            return false;
        }

        var segmentStart = true;
        foreach (var character in segment)
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                segmentStart = false;
                continue;
            }

            if (character == '-' && !segmentStart)
            {
                segmentStart = true;
                continue;
            }

            return false;
        }

        return !segmentStart;
    }
}
