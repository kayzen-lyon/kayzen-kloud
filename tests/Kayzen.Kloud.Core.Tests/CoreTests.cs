// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.Core.Tests;

public sealed class KloudPathTests
{
    [Theory]
    [InlineData(@"\", null)]
    [InlineData(@"\Photos", "Photos")]
    [InlineData(@"\Photos\2026\a.jpg", "Photos")]
    public void Dossier_de_premier_niveau(string path, string? expected) =>
        Assert.Equal(expected, KloudPath.TopFolder(path, isDirectory: !path.EndsWith(".jpg", StringComparison.Ordinal)));

    [Fact]
    public void Fichier_a_la_racine_sans_canal_dedie() =>
        Assert.Null(KloudPath.TopFolder(@"\note.txt", isDirectory: false));

    [Fact]
    public void Chemin_dans_le_canal_aller_retour()
    {
        var within = KloudPath.WithinFolder(@"\Photos\2026\a.jpg", "Photos");
        Assert.Equal(@"2026\a.jpg", within);
        Assert.Equal(@"\Photos\2026\a.jpg", KloudPath.FromFolder("Photos", within));
    }

    [Fact]
    public void Dossier_Telegram_reconnu_sans_tenir_compte_de_la_casse()
    {
        Assert.True(KloudPath.IsMirror(@"\telegram\Famille\x.pdf"));
        Assert.False(KloudPath.IsMirror(@"\Telegrammes\x.pdf"));
    }

    [Fact]
    public void Inclusion_sans_faux_positif_sur_un_prefixe()
    {
        Assert.True(KloudPath.IsSameOrInside(@"\Photos\a.jpg", @"\Photos"));
        Assert.False(KloudPath.IsSameOrInside(@"\Photos2\a.jpg", @"\Photos"));
    }

    [Fact]
    public void Nom_de_discussion_nettoye() => Assert.Equal("A_B_", KloudPath.SafeName("A:B?."));
}

public sealed class CaptionAndChunkingTests
{
    [Fact]
    public void Legende_aller_retour()
    {
        var data = new CaptionData { FilePath = @"2026\a.jpg", FileId = "abc", Size = 42, PartIndex = 1, PartCount = 3, Offset = 7 };
        Assert.Equal(data, CaptionCodec.Decode(CaptionCodec.Encode(data)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Une photo de vacances")]
    [InlineData("#kayzenkloud {pas du json")]
    public void Legende_etrangere_ignoree(string? caption) => Assert.Null(CaptionCodec.Decode(caption));

    [Fact]
    public void Legende_trop_longue_refusee() =>
        Assert.Throws<PathTooLongException>(() => CaptionCodec.Encode(new CaptionData { FilePath = new string('a', 2000) }));

    [Fact]
    public void Decoupage_en_morceaux()
    {
        var plan = Chunking.Plan(25, partSize: 10);
        Assert.Equal([(0, 0L, 10L), (1, 10L, 10L), (2, 20L, 5L)], plan);
        Assert.Single(Chunking.Plan(0));
    }

    [Fact]
    public void Morceau_contenant_une_position()
    {
        Part[] parts = [new(0, 0, 10, 1, 100, "a"), new(1, 10, 5, 1, 101, "b")];
        Assert.Equal(101, Chunking.Locate(parts, 12)?.MessageId);
        Assert.Null(Chunking.Locate(parts, 15));
    }
}

public sealed class SyncTests
{
    private static RemoteItem Item(int id, CaptionData data) => new(id, CaptionCodec.Encode(data), "loc" + id, data.Size);

    [Fact]
    public void Fichier_en_plusieurs_morceaux_reconstitue()
    {
        var folder = new RemoteFolder(1, "Videos");
        var items = new[]
        {
            Item(10, new CaptionData { FilePath = "film.mkv", FileId = "f", Size = 15, PartIndex = 0, PartCount = 2, Offset = 0 }),
            Item(11, new CaptionData { FilePath = "film.mkv", FileId = "f", Size = 15, PartIndex = 1, PartCount = 2, Offset = 10 }),
        };

        var file = Assert.Single(SyncService.BuildFolder(folder, items), e => !e.IsDirectory);
        Assert.Equal(@"\Videos\film.mkv", file.Path);
        Assert.Equal(15, file.Size);
        Assert.Equal(2, file.Parts.Count);
    }

    [Fact]
    public void Fichier_incomplet_ignore()
    {
        var items = new[] { Item(10, new CaptionData { FilePath = "film.mkv", FileId = "f", Size = 15, PartIndex = 1, PartCount = 2, Offset = 10 }) };
        Assert.DoesNotContain(SyncService.BuildFolder(new RemoteFolder(1, "Videos"), items), e => !e.IsDirectory);
    }

    [Fact]
    public void Version_la_plus_recente_gagne()
    {
        var items = new[]
        {
            Item(10, new CaptionData { FilePath = "a.txt", FileId = "v1", Size = 1 }),
            Item(20, new CaptionData { FilePath = "a.txt", FileId = "v2", Size = 2 }),
        };

        var file = Assert.Single(SyncService.BuildFolder(new RemoteFolder(1, "Docs"), items), e => !e.IsDirectory);
        Assert.Equal("v2", file.FileId);
    }
}

public sealed class KloudIndexTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kloud-tests-" + Guid.NewGuid().ToString("N"));

    public KloudIndexTests() => Directory.CreateDirectory(_folder);

    [Fact]
    public void Index_conserve_apres_reouverture()
    {
        var db = Path.Combine(_folder, "index.db");
        var now = DateTime.UtcNow;
        using (var index = new KloudIndex(db))
        {
            index.Upsert(new Entry { Path = @"\Docs", IsDirectory = true, Created = now, Modified = now });
            index.Upsert(new Entry
            {
                Path = @"\Docs\a.txt", Size = 3, FileId = "f", Created = now, Modified = now,
                Parts = [new Part(0, 0, 3, 7, 70, "loc")],
            });
        }

        using var reopened = new KloudIndex(db);
        var file = reopened.Get(@"\docs\A.TXT");
        Assert.NotNull(file);
        Assert.Equal(70, Assert.Single(file.Parts).MessageId);
        Assert.Equal(3, reopened.UsedBytes());
        Assert.NotNull(reopened.Get(@"\Telegram"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
