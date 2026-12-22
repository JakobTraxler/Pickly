using System.Text;
using System.Xml;
using System.Xml.Linq;
using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>
/// Schreibt Bewertungen in XMP-Sidecars (bild.xmp). Bestehende Sidecars (z. B. mit Lightroom-Entwicklungen)
/// werden NICHT überschrieben – es werden nur xmp:Rating und xmp:Label angepasst.
///   Passt       -> xmp:Rating = konfigurierbare Sterne (Standard 5), Label "Green"
///   Passt nicht -> xmp:Rating = -1 (Ablehnen), Label "Red"
///   Unbewertet  -> xmp:Rating = 0, unsere Labels werden entfernt
/// </summary>
public static class XmpSidecarWriter
{
    private static readonly XNamespace X = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    public static string SidecarPathFor(string filePath) => Path.ChangeExtension(filePath, ".xmp");

    public static void Write(string filePath, PhotoRating rating, int pickStars = 5)
    {
        string sidecar = SidecarPathFor(filePath);
        string ratingValue = rating switch
        {
            PhotoRating.Pick => Math.Clamp(pickStars, 1, 5).ToString(),
            PhotoRating.Reject => "-1",
            _ => "0",
        };
        string? label = rating switch
        {
            PhotoRating.Pick => "Green",
            PhotoRating.Reject => "Red",
            PhotoRating.Maybe => "Yellow",
            _ => null,
        };

        XDocument document = File.Exists(sidecar) ? LoadOrNew(sidecar) : CreateNew();
        XElement description = FindOrCreateDescription(document);

        SetValue(description, "Rating", ratingValue);
        if (label is not null)
        {
            SetValue(description, "Label", label);
        }
        else
        {
            string? existing = GetValue(description, "Label");
            if (existing is "Green" or "Red")
                RemoveValue(description, "Label");
        }

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            OmitXmlDeclaration = false,
        };

        string tmp = sidecar + ".tmp";
        using (XmlWriter writer = XmlWriter.Create(tmp, settings))
            document.Save(writer);
        File.Move(tmp, sidecar, overwrite: true);
    }

    private static XDocument LoadOrNew(string path)
    {
        try
        {
            return XDocument.Load(path, LoadOptions.PreserveWhitespace);
        }
        catch
        {
            // Defektes Sidecar: Sicherung behalten, neu anlegen.
            try { File.Copy(path, path + ".bak", overwrite: true); } catch { /* egal */ }
            return CreateNew();
        }
    }

    private static XDocument CreateNew() => new(
        new XDeclaration("1.0", "UTF-8", null),
        new XElement(X + "xmpmeta",
            new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
            new XAttribute(X + "xmptk", "Pickly 2.0"),
            new XElement(Rdf + "RDF",
                new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                new XElement(Rdf + "Description",
                    new XAttribute(Rdf + "about", ""),
                    new XAttribute(XNamespace.Xmlns + "xmp", Xmp.NamespaceName)))));

    private static XElement FindOrCreateDescription(XDocument document)
    {
        XElement? description = document.Descendants(Rdf + "Description")
            .FirstOrDefault(d => d.Attribute(Xmp + "Rating") is not null || d.Element(Xmp + "Rating") is not null)
            ?? document.Descendants(Rdf + "Description").FirstOrDefault();

        if (description is not null)
            return description;

        XElement rdf = document.Descendants(Rdf + "RDF").FirstOrDefault()
                       ?? throw new InvalidDataException("XMP ohne rdf:RDF");
        description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""));
        rdf.Add(description);
        return description;
    }

    private static void SetValue(XElement description, string name, string value)
    {
        if (description.Element(Xmp + name) is { } element)
        {
            element.Value = value;
            return;
        }

        if (description.GetNamespaceOfPrefix("xmp") is null &&
            description.Document?.Root?.GetNamespaceOfPrefix("xmp") is null)
        {
            description.SetAttributeValue(XNamespace.Xmlns + "xmp", Xmp.NamespaceName);
        }
        description.SetAttributeValue(Xmp + name, value);
    }

    private static string? GetValue(XElement description, string name) =>
        description.Attribute(Xmp + name)?.Value ?? description.Element(Xmp + name)?.Value;

    private static void RemoveValue(XElement description, string name)
    {
        description.Attribute(Xmp + name)?.Remove();
        description.Element(Xmp + name)?.Remove();
    }
}
