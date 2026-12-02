using System;
using System.Runtime.CompilerServices;
using ACLLibs;

namespace AnimeStudio
{
    public static class ACLExtensions
    {
        // Decompressed Endfield clips, kept as long as the clip object: every Animator that uses a clip (and the clip's
        // own export) converts it again, and decompression dominated those conversions. Callers only read the arrays.
        private static readonly ConditionalWeakTable<ACLClip, Tuple<float[], float[]>> endfieldFrames = new();
        public static void Process(this ACLClip m_ACLClip, Game game, out float[] values, out float[] times) 
        {
            if (game.Type.IsSRGroup())
            {
                var aclClip = m_ACLClip as MHYACLClip;
                SRACL.DecompressClip(aclClip.m_ClipData, out values, out times);
            }
            else
            {
                switch (m_ACLClip)
                {
                    case EndfieldACLClip endfieldClip when endfieldFrames.TryGetValue(endfieldClip, out var cached):
                        values = cached.Item1;
                        times = cached.Item2;
                        break;
                    case EndfieldACLClip endfieldClip:
                        DBACL.DecompressStandaloneTracks(endfieldClip.TransformTracks, true, out var transformValues, out var transformSamples);
                        DBACL.DecompressStandaloneTracks(endfieldClip.FloatTracks, false, out var floatValues, out var floatSamples);
                        var sampleRate = EndfieldACLClip.ReadSampleRate(endfieldClip.TransformTracks);
                        if (sampleRate == 0f)
                            sampleRate = EndfieldACLClip.ReadSampleRate(endfieldClip.FloatTracks);
                        values = endfieldClip.BuildFrames(transformValues, transformSamples, floatValues, floatSamples, sampleRate, out times);
                        endfieldFrames.AddOrUpdate(endfieldClip, Tuple.Create(values, times));
                        break;
                    case GIACLClip giaclClip:
                        DBACL.DecompressTracks(giaclClip.m_ClipData, giaclClip.m_DatabaseData, out values, out times);
                        break;
                    case ZZZACLClip zzzaclClip:
                        DBACL.DecompressTracksV2(zzzaclClip.m_TransformData, zzzaclClip.m_ScalarData, zzzaclClip.m_databaseData, zzzaclClip.m_DatabaseData, out values, out times);
                        break;
                    case MHYACLClip mhyaclClip:
                        if (game.Type.IsZZZ())
                        {
                            DBACL.DecompressTracks(mhyaclClip.m_ClipData, mhyaclClip.m_databaseData, out values, out times, true);
                        }
                        else
                        {
                            ACL.DecompressClip(mhyaclClip.m_ClipData, out values, out times);
                        }
                        break;
                    default:
                        values = Array.Empty<float>();
                        times = Array.Empty<float>();
                        break;
                }
            }
        }
    }
}
