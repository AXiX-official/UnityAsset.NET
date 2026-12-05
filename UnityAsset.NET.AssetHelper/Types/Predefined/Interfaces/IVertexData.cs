using System.Diagnostics;
using UnityAsset.NET.AssetHelper;
using UnityAsset.NET.Extensions;
using UnityAsset.NET.Files;
using UnityAsset.NET.IO;
using UnityAsset.NET.Types.PreDefined.Interfaces;

namespace UnityAsset.NET.Types.Predefined.Interfaces;

public static class IVertexDataExtension
{
    public static List<StreamInfo> GetStreams(this IVertexData data, UnityRevision version)
    {
        if (data.m_Channels.Length == 0) return [];
        if (data.m_Channels.Length > 32) throw new InvalidDataException("A vertex stream supports at most 32 channels.");
        var streamCount = data.m_Channels.Max(x => x.stream) + 1;
        var streams = new List<StreamInfo>();
        uint offset = 0;
        for (int s = 0; s < streamCount; s++)
        {
            uint chnMask = 0;
            uint stride = 0;
            Debug.Assert(data.m_Channels.Length <= 32);
            foreach (var (m_Channel, chn) in data.m_Channels.WithIndex())
            {
                var dimension = m_Channel.GetMaskedDimension();
                if (version.Major < 2018 && chn == 2 && m_Channel.format == 2 && dimension != 0) dimension = 4;
                if (dimension > 4) throw new InvalidDataException($"Vertex channel {chn} has unsupported dimension {dimension}.");
                if (m_Channel.stream == s && dimension > 0)
                {
                    chnMask |= 1u << chn;
                    stride = Math.Max(stride, checked(m_Channel.offset + dimension * MeshHelper.GetFormatSize(MeshHelper.ToVertexFormat(m_Channel.format, version))));
                }
            }
            streams.Add(new StreamInfo
            {
                channelMask = chnMask,
                offset = offset,
                stride = stride,
                dividerOp = 0,
                frequency = 0
            });
            offset = checked(offset + data.m_VertexCount * stride);
            offset = checked(offset + (16u - 1u)) & ~(16u - 1u); // align to 16 bytes
        }

        return streams;
    }
}

public class StreamInfo
{
    public uint channelMask;
    public uint offset;
    public uint stride;
    public uint align;
    public byte dividerOp;
    public ushort frequency;

    public StreamInfo() { }

    public StreamInfo(IReader reader)
    {
        channelMask = reader.ReadUInt32();
        offset = reader.ReadUInt32();
        stride = reader.ReadByte();
        dividerOp = reader.ReadByte();
        frequency = reader.ReadUInt16();
    }
}