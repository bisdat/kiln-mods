// Inspect the published DLL's CLR member references without loading Kiln or the mod.
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

internal static class PackageChecks
{
    public static void VerifyNavigation(string path)
    {
        var package = new FileInfo(path);
        using var release = ZipFile.OpenRead(package.FullName);
        using var nested = new MemoryStream();
        using var payload = OpenPayload();
        var dll = (payload ?? release).GetEntry(payload == null
            ? "survivor-warehouse/SurvivorWarehouse.dll" : "SurvivorWarehouse.dll")
            ?? throw new InvalidDataException("Missing Warehouse assembly");
        using var image = new MemoryStream();
        using (var input = dll.Open()) input.CopyTo(image);
        image.Position = 0;
        using var pe = new PEReader(image);
        var metadata = pe.GetMetadataReader();
        var members = new HashSet<string>();
        foreach (var handle in metadata.MemberReferences)
        {
            var reference = metadata.GetMemberReference(handle);
            if (reference.Parent.Kind != HandleKind.TypeReference) continue;
            var type = metadata.GetTypeReference((TypeReferenceHandle)reference.Parent);
            if (metadata.GetString(type.Namespace) == "Kiln")
                members.Add(metadata.GetString(type.Name) + "." + metadata.GetString(reference.Name));
        }
        if (!members.Contains("Ui.OpenEntityScreenSession") || !members.Contains("EntityScreenSession.SwitchTo")
            || members.Contains("Ui.OpenEntityScreen"))
            throw new InvalidDataException("Warehouse package must reference the native session open and switch APIs and exclude the legacy open.");
        Console.WriteLine($"PASS {package.Name}: packaged DLL references Ui.OpenEntityScreenSession and EntityScreenSession.SwitchTo");

        ZipArchive? OpenPayload()
        {
            var entry = release.GetEntry(Path.GetFileNameWithoutExtension(package.Name) + ".kiln");
            if (entry == null) return null;
            using var input = entry.Open();
            input.CopyTo(nested);
            nested.Position = 0;
            return new ZipArchive(nested, ZipArchiveMode.Read);
        }
    }
}
