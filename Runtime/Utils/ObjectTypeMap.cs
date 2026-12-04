using System;
using System.Collections.Generic;
using RiseOn.Serializables;
using Sirenix.OdinInspector;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI {
    [Serializable, HideLabel]
    internal class ObjectTypeMap<T> where T : class {
        [SerializeField, Required, LabelText("@$property.Parent.NiceName")]
        private ListSerObject<T> list = new();

        private Dictionary<Type, T> map;

        internal T this[Type type] {
            get {
                if (map.TryGetValue(type, out var item)) return item;

                throw new KeyNotFoundException($"{nameof(ObjectTypeMap<T>)}<{typeof(T).Name}> has no {type.Name}.");
            }
        }

        internal void Build(Object owner) {
            map = new(list.Count);

            for (var i = 0; i < list.Count; i++) {
                var item = list[i];
                var obj = item as Object;
                if (obj == null) {
                    Debug.LogError($"{typeof(T).Name}[{i}] is empty or missing.", owner);
                    continue;
                }

                var type = item.GetType();
                if (map.TryGetValue(type, out var kept)) {
                    Debug.LogError($"{typeof(T).Name}[{i}] {obj.name} duplicates type {type.Name} (kept {(kept as Object)!.name}).", owner);
                    continue;
                }

                map.Add(type, item);
            }
        }
    }
}