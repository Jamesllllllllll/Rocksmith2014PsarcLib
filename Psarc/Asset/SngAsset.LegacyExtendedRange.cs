using Rocksmith2014PsarcLib.Psarc.Models.Sng;
using Rocksmith2014PsarcLib.ReaderExtensions;
using System;
using System.IO;
using System.Text;

namespace Rocksmith2014PsarcLib.Psarc.Asset
{
    public partial class SngAsset
    {
        private void ReadLegacyExtendedRange(BinaryReader reader)
        {
            const int maxLength = 16 * 1024 * 1024;
            var start = reader.BaseStream.Position;
            if (reader.BaseStream.Length - start < 4 ||
                Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RS7X")
                return;

            var version = reader.ReadUInt16();
            var headerSize = reader.ReadUInt16();
            var length = reader.ReadUInt32();
            var numberOfSections = reader.ReadUInt32();
            if (version != 1 || headerSize < 16 || headerSize > length ||
                length > maxLength || length != reader.BaseStream.Length - start ||
                numberOfSections is < 1 or > 4)
                throw new InvalidDataException("Invalid legacy extended-range chart header.");

            reader.BaseStream.Position = start + headerSize;
            var end = start + length;
            var extraColumns = 0;
            var sawTemplates = false;
            var sawTechniques = false;
            var sawPadding = false;
            for (var index = 0; index < numberOfSections; index++)
            {
                if (end - reader.BaseStream.Position < 12)
                    throw new InvalidDataException("Truncated legacy extended-range section header.");

                var name = Encoding.ASCII.GetString(reader.ReadBytes(4));
                var sectionVersion = reader.ReadUInt16();
                var flags = reader.ReadUInt16();
                var sectionLength = reader.ReadUInt32();
                var sectionEnd = reader.BaseStream.Position + sectionLength;
                if (sectionEnd > end || sectionVersion != 1 || (flags & ~1) != 0 ||
                    (index == 0 && name != "STRS"))
                    throw new InvalidDataException("Invalid legacy extended-range section.");

                switch (name)
                {
                    case "STRS" when index == 0:
                        var instrument = reader.ReadByte();
                        var strings = reader.ReadByte();
                        extraColumns = reader.ReadByte();
                        var reserved = reader.ReadByte();
                        if (reserved != 0 ||
                            (instrument == 0
                                ? strings is < 7 or > 8 || extraColumns != strings - 6 || Metadata.StringCount != strings
                                : instrument != 1 || strings is < 5 or > 6 || extraColumns != 0 || Metadata.StringCount != 6))
                            throw new InvalidDataException("Invalid legacy extended-range string layout.");

                        for (var column = 0; column < extraColumns; column++)
                            if (reader.ReadByte() != 6 + column)
                                throw new InvalidDataException("Invalid legacy extended-range string slot.");

                        LegacyExtendedRangeStringCount = strings;
                        ResizeLegacyChordColumns(strings);
                        break;
                    case "CHDT" when extraColumns > 0 && !sawTemplates:
                        sawTemplates = true;
                        if (reader.ReadUInt32() != Chords.Length || sectionLength != 4 + Chords.Length * extraColumns * 2L)
                            throw new InvalidDataException("Invalid legacy extended-range chord template size.");

                        foreach (var chord in Chords)
                        {
                            for (var slot = 6; slot < chord.Frets.Length; slot++)
                            {
                                var fret = reader.ReadSByte();
                                var finger = reader.ReadSByte();
                                if (fret is < -1 or > 24 || finger is < -1 or > 4 || (fret == -1 && finger != -1))
                                    throw new InvalidDataException("Invalid legacy extended-range chord fret or finger.");

                                chord.Frets[slot] = unchecked((byte)fret);
                                chord.Fingers[slot] = unchecked((byte)finger);
                            }
                        }
                        break;
                    case "CHNT" when extraColumns > 0 && !sawTechniques:
                        sawTechniques = true;
                        if (reader.ReadUInt32() != ChordNotes.Length)
                            throw new InvalidDataException("Invalid legacy extended-range chord note count.");

                        foreach (var chord in ChordNotes)
                        {
                            for (var slot = 6; slot < chord.NoteMask.Length; slot++)
                            {
                                if (sectionEnd - reader.BaseStream.Position < 9)
                                    throw new InvalidDataException("Truncated legacy extended-range chord note.");

                                chord.NoteMask[slot] = reader.ReadInt32();
                                chord.SlideTo[slot] = reader.ReadByte();
                                chord.SlideUnpitchTo[slot] = reader.ReadByte();
                                chord.Vibrato[slot] = reader.ReadInt16();
                                var bends = reader.ReadByte();
                                if (bends > 32 || sectionEnd - reader.BaseStream.Position < bends * 12 ||
                                    unchecked((sbyte)chord.SlideTo[slot]) is < -1 or > 24 ||
                                    unchecked((sbyte)chord.SlideUnpitchTo[slot]) is < -1 or > 24)
                                    throw new InvalidDataException("Invalid legacy extended-range chord note technique.");

                                var bendData = chord.BendData[slot];
                                bendData.UsedCount = bends;
                                for (var bend = 0; bend < bends; bend++)
                                    bendData.BendData32[bend] = reader.ReadStruct<BendData32>();
                                chord.BendData[slot] = bendData;
                            }
                        }
                        break;
                    case "PAD0" when flags == 0 && !sawPadding:
                        sawPadding = true;
                        reader.BaseStream.Position = sectionEnd;
                        break;
                    default:
                        throw new InvalidDataException("Unknown or duplicate legacy extended-range section.");
                }

                if (reader.BaseStream.Position != sectionEnd)
                    throw new InvalidDataException("Legacy extended-range section size does not match its contents.");
            }

            if (reader.BaseStream.Position != end)
                throw new InvalidDataException("Unexpected data after legacy extended-range sections.");
        }

        private void ResizeLegacyChordColumns(int width)
        {
            for (var index = 0; index < Chords.Length; index++)
            {
                ref var chord = ref Chords[index];
                Array.Resize(ref chord.Frets, width);
                Array.Resize(ref chord.Fingers, width);
                Array.Resize(ref chord.Notes, width);
                for (var slot = 6; slot < width; slot++)
                {
                    chord.Frets[slot] = byte.MaxValue;
                    chord.Fingers[slot] = byte.MaxValue;
                    chord.Notes[slot] = -1;
                }
            }

            for (var index = 0; index < ChordNotes.Length; index++)
            {
                ref var chord = ref ChordNotes[index];
                Array.Resize(ref chord.NoteMask, width);
                Array.Resize(ref chord.BendData, width);
                Array.Resize(ref chord.SlideTo, width);
                Array.Resize(ref chord.SlideUnpitchTo, width);
                Array.Resize(ref chord.Vibrato, width);
                for (var slot = 6; slot < width; slot++)
                {
                    chord.BendData[slot] = new BendData { BendData32 = new BendData32[32] };
                    chord.SlideTo[slot] = byte.MaxValue;
                    chord.SlideUnpitchTo[slot] = byte.MaxValue;
                }
            }
        }
    }
}
