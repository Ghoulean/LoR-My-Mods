using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The scene's active components of a type, in place of Object.FindObjectsOfType. That call goes through every
    /// loaded object, assets included (some 430,000 in the library), whatever type it looks for: about 18 ms each,
    /// and one state read asked for some 50 lists, so get_game_state cost close to a second of main-thread time and
    /// polling it stuttered the game. Walking the loaded scenes' active hierarchies instead visits only what's in
    /// them (about 9,500 components, 1 ms).
    /// Inside a read (Read()) the scenes are walked once and each type's list is kept: a read changes nothing in the
    /// scene, so the lists stay right for its whole length. Outside one (an action, which may have just opened or
    /// closed something) each call walks afresh.
    /// </summary>
    internal static class SceneObjects
    {
        private static readonly Dictionary<Type, Array> ByType = new Dictionary<Type, Array>();
        private static readonly List<MonoBehaviour> Buffer = new List<MonoBehaviour>();
        private static int _depth;
        private static List<MonoBehaviour> _all;

        /// <summary>The scene objects that live for the whole session sit in their own scene, reached through one of them.</summary>
        public static GameObject SessionAnchor { get; set; }

        /// <summary>Opens a read: until it's disposed, the scenes are walked at most once. Reads nest.</summary>
        public static IDisposable Read()
        {
            _depth++;
            return new Scope();
        }

        /// <summary>As Object.FindObjectsOfType: the active ones (on active game objects), enabled or not.</summary>
        public static T[] All<T>() where T : Component
        {
            if (!typeof(MonoBehaviour).IsAssignableFrom(typeof(T)))
            {
                return Object.FindObjectsOfType<T>();
            }
            if (_depth > 0 && ByType.TryGetValue(typeof(T), out Array cached))
            {
                return (T[])cached;
            }
            List<MonoBehaviour> all = _depth > 0 ? (_all ??= Walk()) : Walk();
            var found = new List<T>();
            foreach (MonoBehaviour mb in all)
            {
                if (mb is T t && mb != null)
                {
                    found.Add(t);
                }
            }
            T[] result = found.ToArray();
            if (_depth > 0)
            {
                ByType[typeof(T)] = result;
            }
            return result;
        }

        /// <summary>As Object.FindObjectOfType: the first active one, or null.</summary>
        public static T First<T>() where T : Component
        {
            T[] found = All<T>();
            return found.Length > 0 ? found[0] : null;
        }

        /// <summary>
        /// As SingletonBehavior&lt;T&gt;.Instance. While the game holds no instance (most of them outside a battle), that
        /// getter runs FindObjectOfType on every call; this looks in the scenes instead.
        /// </summary>
        public static T Singleton<T>() where T : MonoBehaviour
        {
            T held = Held<T>.Field.GetValue(null) as T;
            return held != null ? held : First<T>();
        }

        private static List<MonoBehaviour> Walk()
        {
            var all = new List<MonoBehaviour>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                AddScene(SceneManager.GetSceneAt(i), all);
            }
            if (SessionAnchor != null)
            {
                AddScene(SessionAnchor.scene, all);
            }
            return all;
        }

        private static void AddScene(Scene scene, List<MonoBehaviour> all)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.activeInHierarchy)
                {
                    root.GetComponentsInChildren(false, Buffer);
                    all.AddRange(Buffer);
                }
            }
            Buffer.Clear();
        }

        private static class Held<T> where T : MonoBehaviour
        {
            public static readonly FieldInfo Field = AccessTools.Field(typeof(SingletonBehavior<T>), "_instance");
        }

        private sealed class Scope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (--_depth == 0)
                {
                    _all = null;
                    ByType.Clear();
                }
            }
        }
    }
}
