using System.Xml;
using System.Xml.Linq;

namespace PD.Rendering.Vector;

public static class SvgAssetCodec
{
    internal const int EncodedLimit = 4 * 1024 * 1024;
    internal const int CharacterLimit = 4_000_000;

    public static VectorAsset Import(Stream source) => ImportOwned(AssetInput.Read(source, EncodedLimit));

    public static VectorAsset Import(ReadOnlySpan<byte> source)
    {
        AssetInput.CheckLength(source.Length, EncodedLimit);
        return ImportOwned(source.ToArray());
    }

    public static SvgExportResult Export(VectorAsset asset, double curveTolerance = 0.01)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (!double.IsFinite(curveTolerance) || curveTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(curveTolerance));
        }
        return new SvgWriter(curveTolerance).Export(asset);
    }

    private static VectorAsset ImportOwned(byte[] input)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = CharacterLimit,
            IgnoreComments = true,
            IgnoreWhitespace = true
        };
        try
        {
            using var stream = new MemoryStream(input, writable: false);
            using (XmlReader preflight = XmlReader.Create(stream, settings))
            {
                int elements = 0;
                while (preflight.Read())
                {
                    if (preflight.NodeType == XmlNodeType.ProcessingInstruction)
                    {
                        throw SvgNumbers.Unsupported("processing instruction");
                    }
                    if (preflight.NodeType != XmlNodeType.Element) { continue; }
                    if (++elements > VectorAsset.MaximumNodes || preflight.Depth >= VectorAsset.MaximumDepth ||
                        preflight.AttributeCount > 64)
                    {
                        throw VectorAsset.Limit("XML elements, nesting, or attributes");
                    }
                }
            }
            stream.Position = 0;
            using XmlReader reader = XmlReader.Create(stream, settings);
            XElement root = XDocument.Load(reader, LoadOptions.SetLineInfo).Root ??
                throw SvgNumbers.Invalid("Expected an SVG root.");
            return new SvgReader().Import(root);
        }
        catch (XmlException error)
        {
            throw new AssetException(AssetFailure.InvalidData, error.Message, error.LineNumber, error.LinePosition, error);
        }
    }
}

public sealed class SvgExportResult
{
    internal SvgExportResult(string svg, double maximumGeometryDeviation, int approximatedSegmentCount)
    {
        Svg = svg;
        MaximumGeometryDeviation = maximumGeometryDeviation;
        ApproximatedSegmentCount = approximatedSegmentCount;
    }

    public string Svg { get; }
    public double MaximumGeometryDeviation { get; }
    public int ApproximatedSegmentCount { get; }
}
