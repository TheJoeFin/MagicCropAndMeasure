using AvalonDock;
using AvalonDock.Core.Serialization;
using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace MagickCrop.DockingSpike;

internal static class PaneLayoutFile
{
    private const string Version = "1";
    private const string Envelope = "DockingSpikeLayout";

    internal static void Save(DockingManager dock, Stream destination)
    {
        using var buffer = new MemoryStream();
        new XmlLayoutSerializer(dock).Serialize(buffer);
        buffer.Position = 0;
        var layout = XElement.Load(buffer);
        layout.Descendants("LayoutDocument").Remove();
        layout.Descendants("LayoutDocumentFloatingWindow").Remove();
        new XElement(Envelope, new XAttribute("version", Version), layout).Save(destination);
    }

    internal static void Restore(DockingManager dock, IReadOnlyList<PaneSlot> panes, Stream source)
    {
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 1024 * 1024,
        });
        var envelope = XElement.Load(reader);
        if (envelope.Name != Envelope || (string?)envelope.Attribute("version") != Version ||
            envelope.Element("LayoutRoot") is not { } layout)
        {
            throw new InvalidDataException("This is not a supported docking spike layout.");
        }

        var available = panes.ToDictionary(pane => pane.Id, StringComparer.Ordinal);
        var serializer = new PaneSerializer(dock);
        serializer.LayoutSerializationCallback += (_, args) =>
        {
            if (args.Model is LayoutAnchorable item && item.ContentId is { } id &&
                available.Remove(id, out var slot))
            {
                DockPlacement.AttachPane(slot, item);
                args.Content = slot;
            }
            else
            {
                args.Cancel = true;
            }
        };

        using var layoutText = new StringReader(layout.ToString(SaveOptions.DisableFormatting));
        serializer.Deserialize(layoutText);
    }

    private sealed class PaneSerializer(DockingManager dock) : XmlLayoutSerializer(dock)
    {
        protected override void FixupLayout(ISerializableLayoutRoot layout)
        {
            base.FixupLayout(layout);
            if (layout is not LayoutRoot root || !root.RootPanel.Descendents().OfType<LayoutDocumentPane>().Any())
                throw new InvalidDataException("The saved layout has no docked document area.");
        }
    }
}
