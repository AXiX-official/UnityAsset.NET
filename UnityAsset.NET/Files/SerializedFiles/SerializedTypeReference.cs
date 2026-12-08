using System.Text;
using UnityAsset.NET.IO;

namespace UnityAsset.NET.Files.SerializedFiles;

public class SerializedTypeReference
{
    public string ClassName = String.Empty;

    public string Namespace = String.Empty;
    
    public string AssemblyName = String.Empty;
    
    public SerializedTypeReference() { }
    
    public SerializedTypeReference(string className, string nameSpace, string assemblyName)
    {
        ClassName = className;
        Namespace = nameSpace;
        AssemblyName = assemblyName;
    }
    
    public static SerializedTypeReference Parse(IReader reader)
    {
        if (!reader.TryReadNullTerminatedString(out var className))
            throw new IOException("Failed to read class name string");
        if (!reader.TryReadNullTerminatedString(out var nameSpace))
            throw new IOException("Failed to read namespace string");
        if (!reader.TryReadNullTerminatedString(out var asmName))
            throw new IOException("Failed to read assembly name string");
        return new(
            className,
            nameSpace,
            asmName
        );
    }

    public void Serialize(IWriter writer)
    {
        writer.WriteNullTerminatedString(ClassName);
        writer.WriteNullTerminatedString(Namespace);
        writer.WriteNullTerminatedString(AssemblyName);
    }

    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Serialized Type Reference:");
        sb.AppendLine($"Class Name: {ClassName}");
        sb.AppendLine($"Namespace: {Namespace}");
        sb.AppendLine($"Assembly Name: {AssemblyName}");
        return sb.ToString();
    }
}