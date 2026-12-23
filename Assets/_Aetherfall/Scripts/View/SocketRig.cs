using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>Named attachment points on a character or creature prefab.</summary>
    [DisallowMultipleComponent]
    public sealed class SocketRig : MonoBehaviour
    {
        public const string Head = "head", Right = "right", Left = "left";

        [Serializable]
        public struct Socket
        {
            public string name;
            public Transform transform;
            /// <summary>What hangs here now; the next <see cref="Attach"/> replaces it.</summary>
            public GameObject attached;
        }

        [SerializeField] Socket[] sockets = Array.Empty<Socket>();

        public IReadOnlyList<Socket> Sockets => sockets;

        public void Fill(Socket[] value) => sockets = value;

        public Transform Find(string socket)
        {
            foreach (var s in sockets) if (s.name == socket) return s.transform;
            return null;
        }

        /// <summary>Hangs an instance on a socket in place of whatever is there. Pass null to leave the socket empty.</summary>
        public void Attach(string socket, GameObject instance, Quaternion rotation)
        {
            for (var i = 0; i < sockets.Length; i++)
            {
                if (sockets[i].name != socket) continue;
                var old = sockets[i].attached;
                if (old != null && old != instance)
                {
                    if (Application.isPlaying) { old.SetActive(false); Destroy(old); } else DestroyImmediate(old);
                }
                if (instance != null)
                {
                    instance.transform.SetParent(sockets[i].transform, false);
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = rotation;
                    instance.transform.localScale = Vector3.one;
                }
                sockets[i].attached = instance;
                return;
            }
            throw new ArgumentException($"{name} has no socket '{socket}'");
        }
    }
}
