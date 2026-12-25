using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public class Object
    {
        public static readonly List<GameObject> Objects = new();
        public static int InstantiateCount;
        public static T FindAnyObjectByType<T>() where T : Component => Objects.SelectMany(x => x.Components).OfType<T>().First();
        public static GameObject Instantiate(GameObject source, Transform parent)
        {
            InstantiateCount++;
            var clone = source.Clone();
            clone.transform.SetParent(parent, false);
            return clone;
        }
        public static T Instantiate<T>(T source, Transform parent) where T : Component => Instantiate(source.gameObject, parent).GetComponent<T>();
        public static void Destroy(Object value)
        {
            if (value is GameObject go)
            {
                go.SetActive(false);
                foreach (var child in go.transform.Children.ToArray()) Destroy(child.gameObject);
                foreach (var component in go.Components.ToArray()) Invoke(component, "OnDestroy");
                Objects.Remove(go);
            }
        }
        internal static void Invoke(object target, string method) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(target, null);
    }
}
