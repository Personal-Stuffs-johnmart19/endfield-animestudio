using System;
using ACLLibs;

namespace AnimeStudio
{
    public static class ACLExtensions
    {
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
                    case EndfieldACLClip endfieldClip:
                        DBACL.DecompressStandaloneTracks(endfieldClip.TransformTracks, true, out var transformValues, out var transformSamples);
                        DBACL.DecompressStandaloneTracks(endfieldClip.FloatTracks, false, out var floatValues, out var floatSamples);
                        var sampleRate = EndfieldACLClip.ReadSampleRate(endfieldClip.TransformTracks);
                        if (sampleRate == 0f)
                            sampleRate = EndfieldACLClip.ReadSampleRate(endfieldClip.FloatTracks);
                        values = endfieldClip.BuildFrames(transformValues, transformSamples, floatValues, floatSamples, sampleRate, out times);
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
