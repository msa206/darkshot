using System.Windows.Media;

namespace Darkshot.Tests;

[TestClass]
public class OcrTests
{
    /// <summary>Share of characters that are right, ignoring spaces and case.</summary>
    private static double Accuracy(string want, string got)
    {
        static string Clean(string s) => new([.. s.Where(c => !char.IsWhiteSpace(c)).Select(char.ToLowerInvariant)]);
        (want, got) = (Clean(want), Clean(got));
        var row = Enumerable.Range(0, got.Length + 1).ToArray();
        for (int i = 1; i <= want.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= got.Length; j++)
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (want[i - 1] == got[j - 1] ? 0 : 1)));
        }
        return 1 - (double)row[^1] / Math.Max(1, want.Length);
    }

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(11, false, "Segoe UI")]
    [DataRow(13, false, "Segoe UI")]
    [DataRow(13, true, "Segoe UI")]
    [DataRow(16, false, "Georgia")]
    [DataRow(14, true, "Consolas")]
    [DataRow(32, false, "Segoe UI")]
    public async Task Reads_screen_text(double size, bool dark, string font)
    {
        string[] lines = ["Order 1042 ships on Monday, December 21", "Total: $38.50 with free returns", "Questions? Write to help@example.com", "Printed in PLA at 0.2 mm layers"];
        var picture = Ui.Run(() => Fake.Draw((int)(size * 24), (int)(size * 8), dc =>
        {
            for (int i = 0; i < lines.Length; i++) dc.DrawText(Fake.Text(lines[i], size, dark ? Colors.Gainsboro : Colors.Black, font: font), new(4, 3 + i * size * 1.8));
        }, dark ? Color.FromRgb(0x1E, 0x1F, 0x24) : Colors.White));

        string text = await Ocr.ReadAsync(picture);
        double accuracy = Accuracy(string.Join('\n', lines), text);
        TestContext.WriteLine($"{accuracy:P1}\n{text}");
        Assert.AreEqual(lines.Length, text.Split('\n').Length, text);
        Assert.IsTrue(accuracy >= 0.95, $"{accuracy:P1}\n{text}");
    }

    [TestMethod]
    public async Task Tables_are_read_in_rows_with_tabs()
    {
        string[][] table = [["Item", "Color", "Price"], ["Keychain", "Black", "$6.00"], ["Cake topper", "Gold", "$12.50"], ["Bookmark", "Blue", "$4.25"], ["Name plate", "White", "$18.00"]];
        var picture = Ui.Run(() => Fake.Draw(520, 190, dc =>
        {
            for (int r = 0; r < table.Length; r++)
                for (int c = 0; c < 3; c++) dc.DrawText(Fake.Text(table[r][c], 14, Colors.Black), new(16 + c * 180, 12 + r * 34));
        }));
        string text = await Ocr.ReadAsync(picture);
        Assert.AreEqual(string.Join(Environment.NewLine, table.Select(r => string.Join('\t', r))), text);
    }

    [TestMethod]
    public void Two_columns_of_prose_are_not_mixed()
    {
        var pieces = Enumerable.Range(0, 20).Select(i => new Ocr.Piece($"This is line {i % 10} of the long text in column {i / 10}", i / 10 * 500, i % 10 * 24, 16)).ToList();
        CollectionAssert.AreEqual(pieces.Select(p => p.Text).ToList(), Ocr.Arrange(pieces).ToList());
        Assert.AreEqual(0, Ocr.Arrange([]).Count());
    }

    [TestMethod]
    public async Task Finds_nothing_in_an_empty_picture()
    {
        var picture = new PixelBuffer(300, 200);
        Array.Fill(picture.Data, 0xFFFFFFu);
        Assert.AreEqual("", await Ocr.ReadAsync(picture));
    }

    [TestMethod]
    public async Task Reads_one_short_word_and_tiny_selections()
    {
        var word = Ui.Run(() => Fake.Draw(62, 20, dc => dc.DrawText(Fake.Text("Invoice", 14, Colors.Black), new(5, 0))));
        Assert.AreEqual("Invoice", await Ocr.ReadAsync(word));
        await Ocr.ReadAsync(word.Crop(new(0, 0, 1, 1))); // must not fail
        await Ocr.ReadAsync(word.Crop(new(0, 0, 60, 2)));
    }

    [TestMethod]
    public async Task Long_pictures_are_cut_between_lines()
    {
        var lines = Enumerable.Range(1, 260).Select(i => $"Line number {i} of the list").ToArray();
        var picture = Ui.Run(() => Fake.Draw(420, lines.Length * 25 + 20, dc =>
        {
            for (int i = 0; i < lines.Length; i++) dc.DrawText(Fake.Text(lines[i], 15, Colors.Black), new(12, 10 + i * 25));
        }));
        var slices = Ocr.Slices(picture).ToList();
        Assert.IsTrue(slices.Count >= 4);
        Assert.AreEqual(picture.Height, slices.Sum(s => s.Height));

        string text = await Ocr.ReadAsync(picture);
        Assert.AreEqual(lines.Length, text.Split('\n').Length);
        Assert.IsTrue(Accuracy(string.Join('\n', lines), text) > 0.97);
    }
}
