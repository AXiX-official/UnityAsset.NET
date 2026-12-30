using System.Collections.Frozen;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class PPtrTargetResolver
{
    private static readonly FrozenSet<string> InterfaceTargets =
    [
        "Transform",
        "RenderTexture",
        "Shader",
        "Material",
        "Mesh",
        "OcclusionCullingData",
        "Renderer",
        "OcclusionPortal",
        "ShaderVariantCollection",
        "MonoBehaviour",
        "PhysicMaterial",
        "PhysicsMaterial",
        "Rigidbody",
        "ArticulationBody",
        "AudioMixerGroup",
        "AudioClip",
        "AudioResource",
        "Texture2D",
        "Font",
        "Cubemap",
        "Light",
        "Flare",
        "AnimationClip",
        "MonoScript",
        "Sprite",
        "VulkanDeviceFilterLists",
        "D3D12DeviceFilterLists",
        "Component",
        "TerrainData",
        "LightProbes",
        "LightingSettings",
        "SceneAsset",
        "CapsuleCollider",
        "SphereCollider",
        "ProceduralTexture",
        "SubstanceArchive",
        "ProceduralMaterial",
        "SpeedTreeWindAsset",
        "Prefab",
        "Avatar",
        "NavMeshData",
        "RuntimeAnimatorController",
        "AnimatorStateMachine",
        "AnimatorState",
        "AnimatorStateTransition",
        "AnimatorTransition",
        "PhysicsMaterial2D",
        "Rigidbody2D",
        "Camera",
        "BillboardAsset",
        "AudioMixerSnapshot",
        "AudioMixer",
        "AudioMixerEffectController",
        "VideoClip",
        "AudioSource",
        "ComputeShader",
        "VisualEffectAsset",
        "BrokenPrefabAsset",
        "AudioContainerElement",
        "BlobObject",
        "SortingGroup",
        "BlockShaderContainer",
        "TerrainLayer",
        "AvatarMask",
        "MeshRenderer",
        "SkinnedMeshRenderer",
        "SpriteRenderer",
        "ParticleSystemForceField",
        "ParticleSystem",
        "Collider2D",
        "Preset",
        "Texture3D",
        "NamedObject"
    ];

    public static bool UsesInterface(string typeName) => InterfaceTargets.Contains(Normalize(typeName));

    public static string Resolve(string typeName)
    {
        var name = Normalize(typeName);
        return name switch
        {
            "GameObject" or "SpriteAtlas" => name,
            _ when InterfaceTargets.Contains(name) => InterfaceResolver.GetName(name),
            // Object and targets without a specialized contract use the common object interface.
            _ => "IUnityObject"
        };
    }

    public static string Resolve(TypeTreeRepr pointer) =>
        pointer.IsGenericPPtr ? Resolve(pointer.TypeName[5..^1])
            : throw new ArgumentException("Expected a PPtr node.", nameof(pointer));

    public static string GetDisplayName(string resolvedTarget) =>
        resolvedTarget.StartsWith('I') ? resolvedTarget[1..] : resolvedTarget;

    private static string Normalize(string typeName) => typeName.StartsWith('$') ? typeName[1..] : typeName;
}
