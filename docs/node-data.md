# NodeData plain text

`NodeData.ToString()` uses the same `AssetNode.ToPlainText` formatter as `IUnityObject.ToPlainText()`. The constructor retains the interned type tree so the output can include the Unity type and field name of every member. `ToString(1)` indents the whole tree by one additional level of four spaces.

A collection is displayed as a vector with one child per logical element. For example, two packed `Vector2f` values produce two children, each with `x` and `y` fields. A map displays each serialized pair with its key and value, preserving order and duplicate keys. A pointer displays its target type, file ID and path ID. A NodeData-backed asset uses the same projection when an application calls `ToAssetNode` or `ToPlainText`.

`NodeData.ObjectToString(object)` is still available for a raw value that has no associated type tree.
