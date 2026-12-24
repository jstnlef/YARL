using Microsoft.Extensions.Options;
using YARL.Catalog;

namespace YARL.Tests.Catalog;

public class SongCatalogTests
{
    [Fact]
    public void Describe_RecognizesConfiguredHashesWithoutAChartDirectory()
    {
        var options = Options.Create(new OfficialSongCatalogOptions
        {
            Songs =
            [
                new OfficialSongCatalogSongOptions
                {
                    SongHash = "0123456789abcdef0123456789abcdef01234567",
                    DisplayName = "Test Song",
                    SourceFamily = "yarg"
                }
            ]
        });

        var catalog = new SongCatalog(options);

        var hash = new SongHash("0123456789abcdef0123456789abcdef01234567");
        var knownSong = catalog.Describe(hash);

        Assert.Equal("yarg", knownSong?.SourceFamily);
        Assert.Equal(knownSong, catalog.Describe(new SongHash(hash.Value.ToUpperInvariant())));
        Assert.Null(catalog.Describe(new SongHash("fedcba9876543210fedcba9876543210fedcba98")));
        Assert.Null(catalog.OpenForVerification(hash));
    }
}
