# Roadmap

These are planned. Micro QR, rMQR, GS1 DataBar, USPS Intelligent Mail, Aztec, ITF-14, Codabar, MaxiCode and the [MCP server](https://github.com/sahebansari/TerraFluent.Barcode/tree/main/src/TerraFluent.Barcode.Mcp) have shipped; see [Barcode types](barcode-types.md).

## Reading

`TerraFluent.Barcode.Reader` reads QR codes, Data Matrix, PDF417, Aztec and the main linear formats
from clean PNG and JPEG images, at any rotation; see [Reading barcodes](reading.md). Next: camera
photos with perspective and blur, several PDF417 symbols in one image, Micro QR, rMQR, MaxiCode,
GS1 DataBar, USPS Intelligent Mail, and a `read_barcode` MCP tool.

## Smaller items

- QR code Kanji mode and structured append.
- Data Matrix C40, Text and EDIFACT compaction.
- ITF-14 bearer bars.
- Aztec runes and structured append; MaxiCode ECI and structured append.
- GS1 DataBar Stacked, Stacked Omnidirectional and Expanded Stacked.

Changes in each release are listed in the
[changelog](https://github.com/sahebansari/TerraFluent.Barcode/blob/main/CHANGELOG.md). Ideas and
requests are welcome as [GitHub issues](https://github.com/sahebansari/TerraFluent.Barcode/issues).
