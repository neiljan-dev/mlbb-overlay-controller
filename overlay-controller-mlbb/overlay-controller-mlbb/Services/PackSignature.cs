using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MlbbOverlay.Services;

internal static class PackSignature
{
    // A signed pack is a ZIP with a fixed publisher header. The signature covers every byte after the header.
    private static ReadOnlySpan<byte> Magic => "MLBBPK02"u8;

    private static X509Certificate2 Publisher()
    {
        using var resource = typeof(PackSignature).Assembly.GetManifestResourceStream("MlbbOverlay.PackPublisher.cer")
            ?? throw new InvalidOperationException("The pack publisher certificate is missing.");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        return X509CertificateLoader.LoadCertificate(buffer.ToArray());
    }

#if !CLIENT
    public static void ReserveHeader(FileStream output)
    {
        using var publisher = Publisher();
        using var key = publisher.GetRSAPublicKey()!;
        output.Write(Magic);
        output.Write(new byte[key.KeySize / 8]);
    }

    public static void Sign(FileStream output)
    {
        using var publisher = Publisher();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        using var signingCert = store.Certificates.Find(X509FindType.FindByThumbprint, publisher.Thumbprint, false)
            .FirstOrDefault(c => c.HasPrivateKey && c.RawData.AsSpan().SequenceEqual(publisher.RawData))
            ?? throw new InvalidOperationException("The publisher signing key is missing. Restore your publisher PFX to this Windows account's Personal certificate store.");
        using var key = signingCert.GetRSAPrivateKey()!;
        output.Position = Magic.Length + key.KeySize / 8;
        var signature = key.SignData(output, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        output.Position = Magic.Length;
        output.Write(signature);
    }
#endif

    public static void Verify(FileStream input)
    {
        Span<byte> prefix = stackalloc byte[8];
        if (input.Length < prefix.Length) throw new InvalidDataException("The overlay pack is incomplete.");
        input.ReadExactly(prefix);
        if (!prefix.SequenceEqual(Magic))
        {
#if !CLIENT
            // The author can open their earlier ZIP packs and re-export them with a signature.
            if (prefix.StartsWith("PK\x03\x04"u8)) { input.Position = 0; return; }
#endif
            throw new InvalidDataException("This pack requires a publisher signature. Ask for a pack exported from the Admin edition.");
        }

        using var publisher = Publisher();
        using var key = publisher.GetRSAPublicKey()!;
        var signature = new byte[key.KeySize / 8];
        input.ReadExactly(signature);
        if (!key.VerifyData(input, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("The pack signature is invalid. Obtain a fresh copy from the publisher.");
        input.Position = 0;
    }
}
