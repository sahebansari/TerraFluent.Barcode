using ModelContextProtocol.Protocol;

namespace TerraFluent.Barcode.Mcp.Tests;

public sealed class ReadBarcodeTests(McpServerFixture server) : IClassFixture<McpServerFixture>
{
    [Fact]
    public async Task Reads_a_generated_qr_code_from_base64()
    {
        var png = Barcodes.QrCode("https://terrafluent.dev").ToPng();
        var result = await server.CallAsync("read_barcode", new() { ["image"] = Convert.ToBase64String(png) });

        Assert.NotEqual(true, result.IsError);
        var codes = result.StructuredContent!.Value.GetProperty("codes");
        Assert.Equal(1, codes.GetArrayLength());
        Assert.Equal("qr", codes[0].GetProperty("type").GetString());
        Assert.Equal("https://terrafluent.dev", codes[0].GetProperty("text").GetString());
        Assert.Equal(4, codes[0].GetProperty("corners").GetArrayLength());
    }

    [Fact]
    public async Task Reads_a_data_uri_and_reports_gs1_text()
    {
        var png = Barcodes.Gs1Code128("(01)09501101530003(10)ABC123").ToPng();
        var result = await server.CallAsync("read_barcode", new() { ["image"] = "data:image/png;base64," + Convert.ToBase64String(png) });

        var code = result.StructuredContent!.Value.GetProperty("codes")[0];
        Assert.Equal("gs1-128", code.GetProperty("type").GetString());
        Assert.Equal("(01)09501101530003(10)ABC123", code.GetProperty("gs1Text").GetString());
    }

    [Fact]
    public async Task Reads_a_jpeg_file_from_a_path()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".jpg");
        await File.WriteAllBytesAsync(path, Barcodes.DataMatrix("from a file").ModuleSize(6).ToJpeg());
        try
        {
            var result = await server.CallAsync("read_barcode", new() { ["path"] = path });
            var code = result.StructuredContent!.Value.GetProperty("codes")[0];
            Assert.Equal("datamatrix", code.GetProperty("type").GetString());
            Assert.Equal("from a file", code.GetProperty("text").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Formats_filter_and_no_code_found()
    {
        var png = Barcodes.QrCode("hello").ToPng();
        var result = await server.CallAsync("read_barcode", new() { ["image"] = Convert.ToBase64String(png), ["formats"] = "code128, ean13" });

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(0, result.StructuredContent!.Value.GetProperty("codes").GetArrayLength());
        Assert.Contains("No barcode", result.StructuredContent!.Value.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, "either image")]
    [InlineData("not base64!", null, "not valid base64")]
    [InlineData("R0lGODlhAQABAAAAACw=", null, "GIF")]
    [InlineData(null, "/no/such/file.png", "No file")]
    public async Task Bad_input_is_a_tool_error(string? image, string? path, string expected)
    {
        var args = new Dictionary<string, object?>();
        if (image is not null) args["image"] = image;
        if (path is not null) args["path"] = path;
        var result = await server.CallAsync("read_barcode", args);

        Assert.True(result.IsError);
        Assert.Contains(expected, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
    }
}
