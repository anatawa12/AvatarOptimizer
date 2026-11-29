using System;
using System.Collections.Generic;
using UnityEngine;
namespace Anatawa12.AvatarOptimizer;

partial class Utils
{
    /// <summary>
    /// Temporarily activates the GameObject and its parents so that the GameObject is active in hierarchy.
    /// The activeSelf of them are restored on Dispose.
    /// </summary>
    public static TemporaryActivateInHierarchyScope TemporaryActivateInHierarchy(GameObject gameObject)
    {
        List<GameObject>? activated = null;
        for (var transform = gameObject.transform; transform != null; transform = transform.parent)
        {
            if (transform.gameObject.activeSelf) continue;
            (activated ??= new List<GameObject>()).Add(transform.gameObject);
        }

        if (activated != null)
            foreach (var activatedObject in activated)
                activatedObject.SetActive(true);

        return new TemporaryActivateInHierarchyScope(activated);
    }

    public readonly struct TemporaryActivateInHierarchyScope : IDisposable
    {
        private readonly List<GameObject>? _activated;

        internal TemporaryActivateInHierarchyScope(List<GameObject>? activated)
        {
            _activated = activated;
        }

        public void Dispose()
        {
            if (_activated == null) return;
            foreach (var gameObject in _activated)
                if (gameObject != null)
                    gameObject.SetActive(false);
        }
    }
}
