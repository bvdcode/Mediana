// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal class H264CabacPictureSyntax(H264CabacReader reader, H264Picture target, H264CabacMacroblockState state)
    {
        private int previousDelta;

        public void ReadPcm(ref H264BitReader bits, int address)
        {
            (int x, int y) = target.Grid.Position(address);
            H264IntraMacroblock.ReadPcm(ref bits, target, x, y);
            target.MarkPcmResiduals(address);
            state.Types[address] = 25;
            state.Patterns[address] = 47;
            state.DcFlags[address] = 7;
            target.Quantizers[address] = (byte)target.LumaQuantizer.Offset;
            previousDelta = 0;
            reader.Restart(ref bits);
        }

        public int ReadType(ref H264BitReader bits, int address)
        {
            int context = state.TypeCondition(state.Left(address)) + state.TypeCondition(state.Top(address));
            return H264CabacMacroblockSyntax.ReadIntraType(ref bits, reader, context);
        }

        public void ReadPrediction(ref H264BitReader bits, H264SliceHeader header, int address, int type)
        {
            state.Types[address] = (byte)type;
            if (type == 0 && header.Picture.Transform8x8)
            {
                ReadTransform(ref bits, address);
            }
            (int x, int y) = target.Grid.Position(address);
            if (type == 0)
            {
                Span<H264IntraModeCode> modes = stackalloc H264IntraModeCode[target.Uses8x8Transform(address) ? 4 : 16];
                reader.ReadIntraModes(ref bits, modes);
                target.SetIntraModes(x, y, modes, header.Picture.ConstrainedIntraPrediction);
            }
            else
            {
                target.SetIntra16Modes(x, y);
            }
            if (!target.HasSubsampledChroma)
            {
                return;
            }
            int chromaContext = 64 + state.ChromaModeCondition(state.Left(address)) + state.ChromaModeCondition(state.Top(address));
            int chroma = 0;
            if (reader.Read(ref bits, chromaContext))
            {
                chroma = 1;
                while (chroma < 3 && reader.Read(ref bits, 67))
                {
                    chroma++;
                }
            }
            state.ChromaModes[address] = (byte)chroma;
        }

        public void ReadTransform(ref H264BitReader bits, int address)
        {
            int left = state.Left(address);
            int top = state.Top(address);
            int context = 399 + (left >= 0 && target.Uses8x8Transform(left) ? 1 : 0) + (top >= 0 && target.Uses8x8Transform(top) ? 1 : 0);
            target.Set8x8Transform(address, reader.Read(ref bits, context));
        }

        public int ReadPattern(ref H264BitReader bits, int address, int type)
        {
            int pattern;
            if (type != 0)
            {
                pattern = H264IntraMacroblock.Intra16Pattern(target, type);
            }
            else
            {
                pattern = ReadVariablePattern(ref bits, address);
            }
            state.Patterns[address] = (byte)pattern;
            return pattern;
        }

        private int ReadVariablePattern(ref H264BitReader bits, int address)
        {
            (int left, int top) = state.PatternNeighbours(address);
            int pattern = target.Layout.MacroblockAdaptiveFrameField
                ? ReadMappedLumaPattern(ref bits, address)
                : ReadRasterLumaPattern(ref bits, left, top);
            if (target.HasSubsampledChroma && reader.Read(ref bits, H264CabacPatternContexts.ChromaPresent(left, top)))
            {
                pattern |= reader.Read(ref bits, H264CabacPatternContexts.ChromaAc(left, top)) ? 32 : 16;
            }
            return pattern;
        }

        private int ReadRasterLumaPattern(ref H264BitReader bits, int left, int top)
        {
            int pattern = reader.Read(ref bits, H264CabacPatternContexts.TopLeftLuma(left, top)) ? 1 : 0;
            pattern |= reader.Read(ref bits, H264CabacPatternContexts.TopRightLuma(top, pattern)) ? 2 : 0;
            pattern |= reader.Read(ref bits, H264CabacPatternContexts.BottomLeftLuma(left, pattern)) ? 4 : 0;
            pattern |= reader.Read(ref bits, H264CabacPatternContexts.BottomRightLuma(pattern)) ? 8 : 0;
            return pattern;
        }

        private int ReadMappedLumaPattern(ref H264BitReader bits, int address)
        {
            int pattern = 0;
            for (int block = 0; block < 4; block++)
            {
                int context = 73 + state.MappedLumaPatternCondition(address, block, true, pattern) +
                    2 * state.MappedLumaPatternCondition(address, block, false, pattern);
                if (reader.Read(ref bits, context))
                {
                    pattern |= 1 << block;
                }
            }
            return pattern;
        }

        public void ResetQuantizerDelta() => previousDelta = 0;

        public int ReadQuantizer(ref H264BitReader bits, int type, int pattern, int qp)
        {
            H264Quantizer quantizer = target.LumaQuantizer;
            int delta = 0;
            if (type != 0 || pattern != 0)
            {
                if (reader.Read(ref bits, previousDelta == 0 ? 60 : 61))
                {
                    int mapped = 1;
                    while (reader.Read(ref bits, mapped == 1 ? 62 : 63))
                    {
                        if (++mapped > quantizer.Maximum + 1)
                        {
                            throw new InvalidDataException("The H.264 CABAC quantizer delta exceeds its permitted range.");
                        }
                    }
                    delta = (mapped & 1) == 0 ? -(mapped / 2) : (mapped + 1) / 2;
                }
            }
            previousDelta = delta;
            return quantizer.ApplyDelta(qp, delta);
        }
    }
}
