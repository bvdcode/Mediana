// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Xcf
{
    internal readonly record struct XcfLayer
    {
        public XcfLayer(XcfDocument document, int offset, CancellationToken token)
        {
            XcfReader reader = new(document.Data[offset..]);
            Width = reader.ReadDimension();
            Height = reader.ReadDimension();
            Type = reader.ReadUInt32();
            reader.ReadString();
            X = 0;
            Y = 0;
            Visible = true;
            Opacity = 1;
            uint mode = 0;
            int compositeSpace = 0;
            int compositeMode = 0;
            float? floatOpacity = null;
            bool applyMask = true;
            bool showMask = false;
            bool unsupportedStructure = false;
            bool nested = false;
            while (reader.ReadProperty(out uint property, out ReadOnlySpan<byte> payload))
            {
                token.ThrowIfCancellationRequested();
                XcfReader value = new(payload);
                switch ((XcfProperty)property)
                {
                    case XcfProperty.Opacity:
                        uint opacity = value.ReadUInt32();
                        if (opacity > 255) { throw new InvalidDataException("Invalid XCF layer opacity."); }
                        Opacity = opacity / 255f;
                        break;
                    case XcfProperty.LayerMode: mode = value.ReadUInt32(); break;
                    case XcfProperty.Visible: Visible = value.ReadUInt32() != 0; break;
                    case XcfProperty.ApplyMask: applyMask = value.ReadUInt32() != 0; break;
                    case XcfProperty.ShowMask: showMask = value.ReadUInt32() != 0; break;
                    case XcfProperty.Offsets: X = value.ReadInt32(); Y = value.ReadInt32(); break;
                    case XcfProperty.FloatingSelection: case XcfProperty.Group: unsupportedStructure = true; break;
                    case XcfProperty.ItemPath: nested = payload.Length > 4; break;
                    case XcfProperty.FloatOpacity: floatOpacity = value.ReadSingle(); break;
                    case XcfProperty.CompositeMode: compositeMode = value.ReadInt32(); break;
                    case XcfProperty.CompositeSpace: compositeSpace = value.ReadInt32(); break;
                }
            }
            if (floatOpacity is float actualOpacity)
            {
                if (!float.IsFinite(actualOpacity) || actualOpacity is < 0 or > 1) { throw new InvalidDataException("Invalid XCF layer opacity."); }
                Opacity = actualOpacity;
            }
            ulong pixels = reader.ReadPointer(document.PointerSize);
            ulong mask = reader.ReadPointer(document.PointerSize);
            bool hasEffects = document.Version >= 20 && reader.ReadPointer(document.PointerSize) != 0;
            bool render = Visible && Opacity > 0;
            if (nested || render && (unsupportedStructure || hasEffects || showMask && mask != 0))
            {
                throw new NotSupportedException("XCF layer groups, floating selections, effects or mask display are not supported.");
            }
            UsesLinearCompositing = render && (compositeSpace switch
            {
                0 => mode == 28,
                1 or -1 => true,
                2 or -2 or 4 or -4 => false,
                _ => throw new NotSupportedException("XCF preview supports RGB compositing spaces.")
            });
            if (render && (mode is not (0 or 28) || compositeMode is not (0 or 1 or -1)))
            {
                throw new NotSupportedException("XCF preview supports normal source-over layers in RGB compositing space.");
            }
            if (render && (Type > 5 || Type / 2 != document.ColorModel)) { throw new InvalidDataException("XCF layer type differs from its canvas color model."); }
            int dataStart = document.Data.Length - reader.Remaining;
            Pixels = render ? XcfReader.Offset(pixels, dataStart, document.Data.Length) : 0;
            Mask = render && applyMask && mask != 0 ? XcfReader.Offset(mask, dataStart, document.Data.Length) : 0;
        }

        public int Width { get; }
        public int Height { get; }
        public uint Type { get; }
        public int X { get; }
        public int Y { get; }
        public bool Visible { get; }
        public float Opacity { get; }
        public bool UsesLinearCompositing { get; }
        public int Pixels { get; }
        public int Mask { get; }
        public bool HasAlpha => Type % 2 == 1;
        public int Channels => (Type < 2 ? 3 : 1) + (HasAlpha ? 1 : 0);
    }
}
