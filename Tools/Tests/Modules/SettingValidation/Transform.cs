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
    public class Transform : Component
    {
        public Transform parent;
        public readonly List<Transform> Children = new();
        public Vector3 localPosition, localScale;
        public void SetParent(Transform value, bool worldPositionStays)
        {
            if (IsTransitioning(this) || IsTransitioning(value))
                throw new InvalidOperationException("Reparenting during hierarchy activation/deactivation is not allowed.");
            parent?.Children.Remove(this);
            parent = value;
            value?.Children.Add(this);
        }
        static bool IsTransitioning(Transform value)
        {
            for (var current = value; current != null; current = current.parent)
                if (GameObject.TransitionRoots.Contains(current.gameObject)) return true;
            return false;
        }
    }
}
