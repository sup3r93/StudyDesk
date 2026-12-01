using System.Globalization;
using System.Numerics;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Compares safe three-part SemVer versions without lexical prerelease mistakes or integer overflow.</summary>
internal static class VersionPolicy
{
    /// <summary>Requires a strictly increasing version; prerelease numeric identifiers use numeric ordering.</summary>
    internal static void RequireNewer(string target, string current)
    {
        if (Compare(target, current) <= 0)
        {
            throw new MaintenanceException("version_not_newer", "The update version must be newer than the installed version.");
        }
    }

    /// <summary>Compares only bounded SemVer segments accepted by this installation schema.</summary>
    internal static int Compare(string left, string right)
    {
        (BigInteger[] leftCore, string[] leftPre) = Parse(left);
        (BigInteger[] rightCore, string[] rightPre) = Parse(right);
        for (int index = 0; index < 3; index++)
        {
            int difference = leftCore[index].CompareTo(rightCore[index]);
            if (difference != 0) { return difference; }
        }
        if (leftPre.Length == 0 || rightPre.Length == 0)
        {
            return leftPre.Length == rightPre.Length ? 0 : leftPre.Length == 0 ? 1 : -1;
        }
        for (int index = 0; index < Math.Min(leftPre.Length, rightPre.Length); index++)
        {
            bool leftNumber = BigInteger.TryParse(leftPre[index], NumberStyles.None, CultureInfo.InvariantCulture, out BigInteger leftValue);
            bool rightNumber = BigInteger.TryParse(rightPre[index], NumberStyles.None, CultureInfo.InvariantCulture, out BigInteger rightValue);
            int difference = leftNumber && rightNumber ? leftValue.CompareTo(rightValue)
                : leftNumber != rightNumber ? leftNumber ? -1 : 1
                : string.Compare(leftPre[index], rightPre[index], StringComparison.Ordinal);
            if (difference != 0) { return difference; }
        }
        return leftPre.Length.CompareTo(rightPre.Length);
    }

    /// <summary>Rejects ambiguous leading-zero numeric identifiers and unsupported version syntax.</summary>
    private static (BigInteger[] Core, string[] Pre) Parse(string value)
    {
        if (!PackageLayout.IsVersion(value)) { throw new InvalidDataException("A binary version is not supported by the installation schema."); }
        string[] pieces = value.Split('-', 2);
        string[] core = pieces[0].Split('.');
        string[] pre = pieces.Length == 2 ? pieces[1].Split('.') : [];
        foreach (string number in core.Concat(pre.Where(part => part.All(char.IsAsciiDigit))))
        {
            if (number.Length > 1 && number[0] == '0') { throw new InvalidDataException("Numeric version identifiers cannot contain leading zeros."); }
        }
        return (core.Select(number => BigInteger.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray(), pre);
    }
}
