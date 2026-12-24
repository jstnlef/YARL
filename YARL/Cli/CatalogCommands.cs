using YARL.Catalog;

namespace YARL.Cli;

internal static class CatalogCommands
{
    public static void Run(string[] args)
    {
        try
        {
            if (args is ["catalog", "import", var profile, var family, var source, var destination])
            {
                var release = OfficialRelease.Import(profile, family, source, destination);
                Console.WriteLine($"Imported {release.Songs.Length} songs from {release.Tag} ({release.ReleaseId}).");
            }
            else if (args is ["catalog", "inspect", var file])
            {
                var setlist = OfficialRelease.ReadProfile(file);
                Console.WriteLine($"{setlist.Metadata.Name} ({setlist.Uuid})");
                Console.WriteLine($"{setlist.Version.Version.Tag} ({setlist.Version.Version.Uuid}), {setlist.Metadata.Songs.Length} songs");
            }
            else
            {
                throw new ArgumentException("Usage: YARL catalog inspect PROFILE or YARL catalog import PROFILE FAMILY SOURCE DESTINATION");
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Console.Error.WriteLine(error.Message);
            Environment.ExitCode = 1;
        }
    }
}
