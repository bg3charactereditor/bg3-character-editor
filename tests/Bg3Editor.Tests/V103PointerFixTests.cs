using System.Text;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.0.3 pointer fix. An all-items save written by v1.0.2 had two kinds of
/// bad references that its checks missed:
/// 1. The Sussur Flower's sense row pointed at a private 64-byte copy that
///    packing dropped, so the pointer was left past the end of the data. The
///    game points that row at its shared awareness row that holds 0.
/// 2. A name that only side arrays point at ("Interrupt_Overwhelm" in the
///    interrupt preferences) was rewritten by a text-pool insert. Its last
///    bytes plus padding ("elm" and five zeros, 0x6D6C65) were taken for a
///    pointer once the working data grew past 7,171,173 bytes.
/// </summary>
public class V103PointerFixTests
{
    private const string SussurFlower = "8706eab3-e05b-478d-833e-308379972dad";
    private const string Longsword = "1865323f-b428-4791-a0a9-578841e57463";
    private static readonly byte[] Interrupt = Encoding.ASCII.GetBytes("Interrupt_Overwhelm");

    private sealed record Opened(LsfDocument Globals, NewAgeBlob Blob, string Hero);

    private static Opened Open()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        var package = LspkPackage.Read(lsv!);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        string hero = new SaveService().Load(lsv!).Characters.First(c => c.InParty).EntityId;
        return new Opened(globals, blob, hero);
    }

    private static CatalogItem Built(string template) =>
        BuiltInItemCatalog.All.Single(item => item.Template.Equals(template, StringComparison.OrdinalIgnoreCase));

    private static int Find(NewAgeBlob blob, byte[] needle) =>
        blob.Bytes.AsSpan(NewAgeBlob.HeaderLength, (int)blob.DataSize).IndexOf(needle);

    private static ulong TemplatePoolEnd(NewAgeBlob blob)
    {
        ulong end = 0;
        foreach (var name in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            var table = blob.Require(name);
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = blob.Row(name, row);
                if (data.Length >= 12 && BinaryUtil.U32(data, 8) == 36)
                    end = Math.Max(end, BinaryUtil.U64(data, 0) + 36);
            }
        }
        return end;
    }

    [Fact, Trait("Category", "Core")]
    public void SussurFlowerSensePointsAtTheSharedAwarenessRow()
    {
        var save = Open();
        var items = new List<(CatalogItem Item, int Amount)> { (Built(Longsword), 1), (Built(SussurFlower), 1), (Built(Longsword), 1) };
        var result = ItemAdder.AddBatchSkipping(save.Globals, save.Blob, save.Hero, items);
        Assert.Empty(result.Refused);
        var blob = result.Blob;
        var flower = ItemAdder.ReadFactoryItems(save.Globals).Last(item => item.Template.Equals(SussurFlower, StringComparison.OrdinalIgnoreCase));
        Assert.True(blob.TryOwnerRow(NewAgeBlob.SenseComponent, blob.EntityIndex[flower.EntityId], out int row));
        ulong pointer = BinaryUtil.U64(blob.Row(NewAgeBlob.SenseComponent, row), 0);
        Assert.True(blob.TryAwarenessRow(0, out ulong shared));
        Assert.Equal(shared, pointer);
        Assert.Equal(0UL, BinaryUtil.U64(blob.ReadData(pointer, 8).ToArray(), 0));
        blob.VerifyPointersAtRows(NewAgeBlob.SenseComponent, NewAgeBlob.AwarenessTable, "sense");
        blob.VerifyGameLayout();
    }

    [Fact, Trait("Category", "Core")]
    public void SideArrayNameSurvivesAPoolInsertInALargeWorkingBlock()
    {
        var save = Open();
        var blob = save.Blob;
        int at = Find(blob, Interrupt);
        Assert.True(at >= 0);
        ulong tail = BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + at + 16);
        Assert.Equal(0x6D6C65UL, tail);
        // Grow the working block past the number the name's last bytes form,
        // as a large batch does, then insert one template name.
        blob.Append(new byte[(int)(tail - blob.DataSize) + 4096]);
        Assert.True(blob.DataSize > tail);
        blob.Insert(TemplatePoolEnd(blob), Encoding.ASCII.GetBytes("00000000-0000-4000-8000-000000000000"));
        Assert.Equal(at, Find(blob, Interrupt));
        Assert.Contains(blob.SideTextRanges(), range => range.Begin == (ulong)at && range.End == (ulong)at + 19);
    }

    [Fact, Trait("Category", "Core")]
    public void SenseCheckAcceptsTheGameSaveAndRefusesADanglingPointer()
    {
        var save = Open();
        save.Blob.VerifyPointersAtRows(NewAgeBlob.SenseComponent, NewAgeBlob.AwarenessTable, "sense");
        var damaged = new NewAgeBlob((byte[])save.Blob.WrittenBytes().Clone());
        BinaryUtil.WriteU64(damaged.Row(NewAgeBlob.SenseComponent, 0), 0, damaged.DataSize + 64);
        Assert.Throws<SaveFormatException>(() => damaged.VerifyPointersAtRows(NewAgeBlob.SenseComponent, NewAgeBlob.AwarenessTable, "sense"));
        var shifted = new NewAgeBlob((byte[])save.Blob.WrittenBytes().Clone());
        ulong pointer = BinaryUtil.U64(shifted.Row(NewAgeBlob.SenseComponent, 0), 0);
        BinaryUtil.WriteU64(shifted.Row(NewAgeBlob.SenseComponent, 0), 0, pointer + 4);
        Assert.Throws<SaveFormatException>(() => shifted.VerifyPointersAtRows(NewAgeBlob.SenseComponent, NewAgeBlob.AwarenessTable, "sense"));
    }

    [Fact, Trait("Category", "Core")]
    public void TextCheckAcceptsARepackAndRefusesALostName()
    {
        var save = Open();
        var before = NewAgePacker.ReferencedTexts(save.Blob);
        Assert.Contains("Interrupt_Overwhelm", before);

        var repacked = new NewAgeBlob((byte[])save.Blob.WrittenBytes().Clone());
        repacked.PackWorkingLayout();
        NewAgePacker.VerifyTextsKept(before, repacked);

        // The v1.0.2 damage: one byte of the name rewritten as if it were a pointer.
        var damaged = new NewAgeBlob((byte[])save.Blob.WrittenBytes().Clone());
        int at = Find(damaged, Interrupt);
        damaged.Bytes[NewAgeBlob.HeaderLength + at + 16] = 0x89;
        damaged.MarkChanged();
        damaged.PackWorkingLayout();
        Assert.Throws<SaveFormatException>(() => NewAgePacker.VerifyTextsKept(before, damaged));
    }
}
