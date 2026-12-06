# Type tree compiler

A serialized file identifies each object by class and type hash. Its embedded type tree, or the release tree for its Unity version from a TPK catalog, supplies the field order and wire layout. The runtime compiles the schemas a session needs together. Calls to the generated constructor, `Write` and `ToAssetNode` then operate on that particular layout.

## From a tree to a constructor

1. **Normalize the input.** Both embedded trees and TPK nodes enter through `TypeTreeRepr.Create`. Nodes are interned with their field name, original Unity type spelling, children and alignment. The structural hash used for a class name excludes the root field name. `Kind` captures wire semantics once. Consumers use `Element` for the data child of a sequence or map.
2. **Describe the interface.** `Model/UnitySchemaBuilder` enumerates fields in serialized order. `UnityTypeResolver` translates member types and merges declarations across versions for the offline interface generator. It can unify the signedness of integers of the same width, mark a field optional or use a `RefSum` for alternatives. The runtime looks up the resulting declarations in `Schema/InterfaceSchemaTable` and the hand-written schema entries.
3. **Resolve concrete types.** `Compiler/SemanticModelBuilder` consumes one version per runtime class. It resolves each field to an IR type, records its interface declaration and alignment, and discovers nested classes. Interned node identity is used for the field cache. Generated class identity includes the requested class name and the tree hash, because two classes can share a base layout. Generic `Keyframe<T>` and `AnimationCurve<T>` infer their argument from the keyframe value. A `PPtr<T>` selects the known target interface or the common `IUnityObject` contract.
4. **Emit C#.** `UnityTypeCompiler.Generate` builds one namespace per call. `RoslynTypeBuilder` creates properties and dispatches to the reader, writer and AssetNode partials. Each partial follows the same IR recursively. The IO helpers consume the count prefix and each element's padding. The generated member code handles final field padding. AssetNode projection walks the decoded values and uses the schema's original field names.
5. **Bind the runtime types.** `Types/TypeRegistry.LoadTypes` compiles the syntax, loads a collectible assembly and binds reader delegates by serialized type hash. `UnityObjectFactory` uses the session's factory for subsequent objects. Predefined classes and MonoBehaviour have dedicated runtime handling. Use `TypeRegistryOptions.WriteGeneratedSource` with a cache directory to inspect the generated C#.

## Layout rules

| Unity input | Representation and handling |
| --- | --- |
| Scalar aliases | `SInt32` and `int`, for example, share a kind and one reader/writer mapping. Unity `char` is one byte. The original spelling remains available for text output. |
| Strings and typeless data | The string node's Array child describes UTF-8 bytes. `ReadSizedString` consumes the byte count, bytes and final four-byte padding. `TypelessData` uses its hand-written codec. |
| Arrays | `vector`, `staticvector`, `set` and raw `Array` support direct size/data or a single Array wrapper. A class-shaped node whose only child is Array (including `fixed_bitset`) is also a sequence. A structure with an Array followed by another field preserves both members. |
| Maps and pairs | A map holds a counted sequence of pairs. The generated property is a tuple array, preserving entry order and duplicate keys. The key, value, pair and containing field have distinct alignment points. A pair outside a map is an ordinary two-element tuple. |
| Packed vectors | An unpadded scalar run can be read or written in bulk. For plain predefined structs such as `Vector3f`, native-order data can be copied as a block. Foreign-order data uses component-wise IO. Aligned elements use their element codecs. `ChannelInfo.dimension` retains its full byte, including flags. `GetMaskedDimension()` exposes the component count. |
| Interfaces | The wire tree selects one representation for each version. Reading converts it to the declared interface type. Writing and inspection extract this version's payload from nullable fields and `RefSum`. A concrete nested class may be exposed through an interface. Hand-written stand-ins supply their own IO and tree projection. |
| Class names and identifiers | A derived asset can reuse the base tree name. A top-level asset with a string `m_Name` may implement `INamedObject`. The nested Avatar `Collider` owns the generated `ICollider` contract. C# member names are sanitized, field access is qualified with `this`, and temporary names come from `LocalNames` and their projection paths. |

## NodeData and AOT

The interpreter reads the same `Kind`, element schema and alignment into primitive values, arrays, ordered map entries and member slots. The build-time source generator emits typed adapters for the public interfaces. Their variant predicates also use `Kind`; a raw `Array` and its wrapped equivalent select the same variant. The raw interpreter preserves boxed slots for Unity char arrays. A typed `byte[]` property converts those slots on read and restores them on write.

## Regression checks

Run the compiler tests in both configurations. The Roslyn tests build and call a generated class on little- and big-endian bytes, inspect its fields, and compare the bytes written by both backends. The NodeData configuration exercises the generated Font adapter's char-array property.

```sh
dotnet test tests/UnityAsset.NET.Tests -p:UnityAssetTargetFramework=net10.0 --filter FullyQualifiedName~TypeTreeCompilerTests
dotnet test tests/UnityAsset.NET.Tests -p:UnityAssetTargetFramework=net10.0 -p:UnityAssetNodeData=true --filter FullyQualifiedName~TypeTreeCompilerTests
```
