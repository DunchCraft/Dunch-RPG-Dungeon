using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>Swaps between the modelled states of a prop, such as intact and shattered.</summary>
    [DisallowMultipleComponent]
    public sealed class PropStates : MonoBehaviour
    {
        [Serializable]
        public struct State { public string name; public GameObject[] objects; }

        [SerializeField] State[] states = Array.Empty<State>();
        [SerializeField] string current;

        public IReadOnlyList<State> States => states;
        public string Current => current;

        public void Fill(State[] value, string initial) { states = value; Show(initial); }

        public void Show(string state)
        {
            if (Array.FindIndex(states, s => s.name == state) < 0) throw new ArgumentException($"{name} has no state '{state}'");
            foreach (var s in states) foreach (var o in s.objects) o.SetActive(s.name == state);
            current = state;
        }
    }
}
