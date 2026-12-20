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
    public class GameObject : Object
    {
        internal static readonly HashSet<GameObject> TransitionRoots = new();
        internal readonly List<Component> Components = new();
        public string name;
        public bool activeSelf = true;
        public bool activeInHierarchy => activeSelf && (transform.parent?.gameObject.activeInHierarchy ?? true);
        public Transform transform;
        public Func<GameObject> Clone;
        public GameObject(string name = "Object", params Type[] types)
        {
            this.name = name;
            transform = types.Contains(typeof(RectTransform)) ? new RectTransform() : new Transform();
            transform.gameObject = this;
            Components.Add(transform);
            Objects.Add(this);
        }
        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { gameObject = this };
            Components.Add(component);
            if (component is TMPro.TextMeshProUGUI) AddComponent<CanvasRenderer>();
            return component;
        }
        public T GetComponent<T>() where T : Component => Components.OfType<T>().First();
        public bool TryGetComponent<T>(out T value) where T : Component
        {
            value = Components.OfType<T>().FirstOrDefault();
            return value != null;
        }
        public void SetActive(bool active)
        {
            var subtree = Descendants().ToArray();
            var before = subtree.Select(x => x.activeInHierarchy).ToArray();
            activeSelf = active;
            TransitionRoots.Add(this);
            try
            {
                for (var i = 0; i < subtree.Length; i++)
                {
                    if (before[i] == subtree[i].activeInHierarchy) continue;
                    foreach (var component in subtree[i].Components.ToArray())
                        Invoke(component, subtree[i].activeInHierarchy ? "OnEnable" : "OnDisable");
                }
            }
            finally { TransitionRoots.Remove(this); }
        }
        internal IEnumerable<GameObject> Descendants()
        {
            yield return this;
            foreach (var child in transform.Children.ToArray())
                foreach (var value in child.gameObject.Descendants()) yield return value;
        }
    }
}
