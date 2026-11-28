using Rocksmith2014PsarcLib.Crypto;
using Rocksmith2014PsarcLib.Psarc.Models.Sng;
using Rocksmith2014PsarcLib.ReaderExtensions;
using System;
using System.IO;
using Action = Rocksmith2014PsarcLib.Psarc.Models.Sng.Action;

namespace Rocksmith2014PsarcLib.Psarc.Asset
{
    public partial class SngAsset : PsarcAsset
    {
        [Flags]
        public enum AssetFlags
        {
            None = 0,
            Compressed = 1,
            Encrypted = 2
        }

        internal bool RequireExtendedRangeHeader { get; init; }

        public int? ExtendedRangeStringCount { get; private set; }
        public int? LegacyExtendedRangeStringCount { get; private set; }

        public Bpm[] BPMs;
        public Phrase[] Phrases;
        public Chord[] Chords;
        public ChordNotes[] ChordNotes;
        public Vocal[] Vocals;
        public SymbolsHeader[] SymbolHeaders;
        public SymbolsTexture[] SymbolTextures;
        public SymbolDefinition[] SymbolDefinitions;
        public PhraseIteration[] PhraseIterations;
        public PhraseExtraInfoByLevel[] PhraseExtraInfo;
        public NLinkedDifficulty[] NLD;
        public Action[] Actions;
        public Event[] Events;
        public Tone[] Tones;
        public Dna[] DNAs;
        public Section[] Sections;
        public Arrangement[] Arrangements;
        public Metadata Metadata;

        public override void ReadFrom(MemoryStream stream)
        {
            base.ReadFrom(stream);

            //Decrypt/uncompress
            using (var dcStream = new DecryptStream(stream, DecryptStream.DecryptMode.SNG, stream.Length))
            {
                var reader = dcStream.Reader;
                LegacyExtendedRangeStringCount = null;
                ExtendedRangeStringCount = ReadExtendedRangeHeader(reader);
                if (RequireExtendedRangeHeader && !ExtendedRangeStringCount.HasValue)
                    throw new InvalidDataException("Extended-range arrangement is missing its RSXR (SNXR) chart header.");

                //Read beats
                BPMs = reader.ReadStructArray<Bpm>();

                //Read phrases
                Phrases = reader.ReadStructArray<Phrase>();

                //Read chords
                Chords = ExtendedRangeStringCount is int chordWidth
                    ? ReadExtendedRangeRecords(reader, 36 + 6 * chordWidth, () => ReadChord(reader, chordWidth))
                    : reader.ReadStructArray<Chord>();

                //Read chord notes
                ChordNotes = ExtendedRangeStringCount is int chordNoteWidth
                    ? ReadExtendedRangeRecords(reader, 396 * chordNoteWidth, () => ReadChordNotes(reader, chordNoteWidth))
                    : reader.ReadStructArray<ChordNotes>();

                //Read vocals
                Vocals = reader.ReadStructArray<Vocal>();

                //Read symbols if there were vocals
                if (Vocals.Length > 0)
                {
                    //Read symbols header
                    SymbolHeaders = reader.ReadStructArray<SymbolsHeader>();

                    //Read symbols texture
                    SymbolTextures = reader.ReadStructArray<SymbolsTexture>();

                    //Read symbols definition
                    SymbolDefinitions = reader.ReadStructArray<SymbolDefinition>();
                }

                //Read phrase iterations
                PhraseIterations = reader.ReadStructArray<PhraseIteration>();

                //Read phrase extra info
                PhraseExtraInfo = reader.ReadStructArray<PhraseExtraInfoByLevel>();

                //Read linked difficulties
                NLD = reader.ReadStructArray<NLinkedDifficulty>();

                //Read actions
                Actions = reader.ReadStructArray<Action>();

                //Read events
                Events = reader.ReadStructArray<Event>();

                //Read tones switch events
                Tones = reader.ReadStructArray<Tone>();

                //Read DNAs
                DNAs = reader.ReadStructArray<Dna>();

                //Read sections
                Sections = reader.ReadStructArray<Section>();

                //Read arrangements
                Arrangements = reader.ReadStructArray<Arrangement>();

                //Read metadata
                Metadata = reader.ReadStruct<Metadata>();
                if (ExtendedRangeStringCount is int stringCount && Metadata.StringCount != stringCount)
                    throw new InvalidDataException("RSXR chart tuning does not match its string count.");
                if (!ExtendedRangeStringCount.HasValue)
                    ReadLegacyExtendedRange(reader);
            }
        }

        private static int? ReadExtendedRangeHeader(BinaryReader reader)
        {
            const uint snxrMagic = 0x52584e53;
            if (reader.ReadUInt32() != snxrMagic)
            {
                reader.BaseStream.Position -= sizeof(uint);
                return null;
            }

            var version = reader.ReadByte();
            var instrument = reader.ReadByte();
            var stringCount = reader.ReadByte();
            var reserved = reader.ReadByte();
            var validWidth = instrument switch
            {
                0 => stringCount is >= 6 and <= 8,
                1 => stringCount is >= 4 and <= 6,
                _ => false
            };
            if (version != 1 || reserved != 0 || !validWidth)
                throw new InvalidDataException("Unsupported RSXR chart header.");

            return stringCount;
        }

        private static T[] ReadExtendedRangeRecords<T>(BinaryReader reader, int recordSize, Func<T> readRecord)
        {
            var count = reader.ReadInt32();
            var remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (count < 0 || count > remaining / recordSize)
                throw new InvalidDataException("Invalid RSXR chord record count.");

            var records = new T[count];
            for (var i = 0; i < records.Length; i++)
                records[i] = readRecord();

            return records;
        }

        private static Chord ReadChord(BinaryReader reader, int stringCount)
        {
            return new Chord
            {
                Mask = reader.ReadUInt32(),
                Frets = reader.ReadBytes(stringCount),
                Fingers = reader.ReadBytes(stringCount),
                Notes = reader.ReadIntArray(stringCount),
                Name = reader.ReadString(32)
            };
        }

        private static ChordNotes ReadChordNotes(BinaryReader reader, int stringCount)
        {
            return new ChordNotes
            {
                NoteMask = reader.ReadIntArray(stringCount),
                BendData = reader.ReadStructArray<BendData>(stringCount),
                SlideTo = reader.ReadBytes(stringCount),
                SlideUnpitchTo = reader.ReadBytes(stringCount),
                Vibrato = reader.ReadShortArray(stringCount)
            };
        }
    }
}
