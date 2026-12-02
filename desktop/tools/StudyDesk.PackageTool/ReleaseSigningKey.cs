using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using StudyDesk.Maintenance;

namespace StudyDesk.PackageTool;

/// <summary>Imports one explicit, bounded, owner-only local private RSA PEM and promptly clears its managed buffers.</summary>
internal static class ReleaseSigningKey
{
    private const int MaximumKeyBytes = 64 * 1024;

    /// <summary>Obtains the path only after source approval and never retains it in the returned signing object or diagnostics.</summary>
    internal static RSA Load(Func<string?> pathProvider, string canonicalSource, CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[MaximumKeyBytes];
        char[] characters = new char[MaximumKeyBytes];
        RSA? key = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string suppliedPath = pathProvider() ?? throw new PackageBuildException("signing_key_missing");
            string path = PackageBuilder.AbsoluteLocalPath(suppliedPath, file: true);
            cancellationToken.ThrowIfCancellationRequested();
            using IDisposable parents = MaintenanceFileSystem.GuardParents(path);
            string keyDirectory = MaintenanceFileSystem.CanonicalDirectoryPath(Path.GetDirectoryName(path)!);
            if (keyDirectory.Equals(canonicalSource, StringComparison.OrdinalIgnoreCase)
                || keyDirectory.StartsWith(canonicalSource + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new PackageBuildException("signing_key_in_source");
            }
            using FileStream input = MaintenanceFileSystem.OpenExternal(path, MaximumKeyBytes);
            PrivatePathSecurity.RequirePrivateKey(input);
            int length = 0;
            while (length < bytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = input.Read(bytes, length, bytes.Length - length);
                if (count == 0) { break; }
                length += count;
            }
            if (length == 0 || input.ReadByte() != -1) { throw new PackageBuildException("signing_key_invalid"); }
            int textLength = new UTF8Encoding(false, true).GetChars(bytes.AsSpan(0, length), characters);
            ReadOnlySpan<char> text = characters.AsSpan(0, textLength);
            PemFields fields = PemEncoding.Find(text);
            ReadOnlySpan<char> label = text[fields.Label];
            (int start, int countCharacters) = fields.Location.GetOffsetAndLength(textLength);
            if (!(label.SequenceEqual("PRIVATE KEY") || label.SequenceEqual("RSA PRIVATE KEY"))
                || !text[..start].Trim().IsEmpty || !text[(start + countCharacters)..].Trim().IsEmpty)
            {
                throw new PackageBuildException("signing_key_invalid");
            }
            key = RSA.Create();
            key.ImportFromPem(text);
            if (key.KeySize is < 3072 or > 8192) { throw new PackageBuildException("signing_key_invalid"); }
            cancellationToken.ThrowIfCancellationRequested();
            RSA result = key;
            key = null;
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (PackageBuildException) { throw; }
        catch (Exception error) when (PackageBuilder.IsExpected(error))
        {
            // Do not retain an inner exception that might contain the private filesystem path.
            throw new PackageBuildException("signing_key_invalid");
        }
        finally
        {
            key?.Dispose();
            CryptographicOperations.ZeroMemory(bytes);
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(characters.AsSpan()));
        }
    }
}
