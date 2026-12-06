using System.Windows.Forms;
using ReType.App;
using Xunit;

namespace ReType.Tests;

public class DropFormTests
{
    [Fact]
    public void SetFiles_Image_OffersConvertibleTargetsOnly()
    {
        using var form = new DropForm((_, _) => Task.FromResult<string?>(null));
        Assert.True(form.AllowDrop);

        form.SetFiles([@"C:\t\photo.jpg"]);

        var items = form.TargetFormatsForTest;
        Assert.Contains(".webp", items);
        Assert.Contains(".png", items);
        Assert.DoesNotContain(".jpg", items); // same format is not a conversion
        Assert.True(form.ConvertEnabledForTest);
    }

    [Fact]
    public void SetFiles_MixedCategories_OfferNothingAndExplainWhy()
    {
        using var form = new DropForm((_, _) => Task.FromResult<string?>(null));
        form.SetFiles([@"C:\t\photo.jpg", @"C:\t\song.wav"]);

        Assert.Empty(form.TargetFormatsForTest);
        Assert.False(form.ConvertEnabledForTest);
        Assert.Contains("混在", form.InstructionTextForTest);
    }

    [Fact]
    public void SetFiles_UnknownExtension_DisablesConvert()
    {
        using var form = new DropForm((_, _) => Task.FromResult<string?>(null));
        form.SetFiles([@"C:\t\archive.xyz"]);

        Assert.Empty(form.TargetFormatsForTest);
        Assert.False(form.ConvertEnabledForTest);
    }

    [Fact]
    public void Constructor_RespectsKeepOriginalDefault()
    {
        using var form = new DropForm(
            (_, _, _, _) => Task.FromResult<string?>(null),
            keepOriginalDefault: true);

        Assert.True(form.KeepOriginalCheckedForTest);
    }
}
