using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>A UI object's subtree as it is now (for building UI that copies the game's own: 5.3's Lorebook tab).</summary>
internal static partial class ControlTools
{
    private static void RegisterUiTree(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "ui_tree",
            "Read only, for mod development: the subtree of a loaded object (inactive ones too) by its hierarchy path (exact, else the " +
            "first whose path ends with it, else the first whose name is it): each node's name, whether it is active, its components, its " +
            "RectTransform (anchors, pivot, position, size), and for a text its string, font, size, colour and alignment, for an image its " +
            "sprite, colour and type, for a button whether it is interactable. depth (default 3) limits how far down; maxNodes (default 300). " +
            "sprites: instead, the names (and sizes) of the loaded sprites whose name contains this text (case-insensitive; at most 300).",
            (Func<string, string>)UiTreeTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"path\": {\"type\": \"string\", \"description\": \"The object's hierarchy path, its end, or its name.\"}, " +
            "\"depth\": {\"type\": \"integer\", \"description\": \"How many levels below it (default 3).\"}, " +
            "\"maxNodes\": {\"type\": \"integer\", \"description\": \"At most this many nodes (default 300).\"}, " +
            "\"sprites\": {\"type\": \"string\", \"description\": \"List loaded sprites whose name contains this instead.\"}}}",
            readOnly: true);
    }

    private static string UiTreeTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string sprites = Str(args, "sprites");
        if (sprites != null)
        {
            List<string> found = Resources.FindObjectsOfTypeAll<Sprite>()
                .Where(s => s != null && s.name.IndexOf(sprites, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(s => $"{s.name} ({s.rect.width:0}x{s.rect.height:0})").Distinct().OrderBy(n => n).Take(300).ToList();
            return Json(new { sprites = found, count = found.Count });
        }

        string path = Str(args, "path") ?? throw new ArgumentException("path or sprites is required");
        int depth = Int(args, "depth") ?? 3;
        int maxNodes = Int(args, "maxNodes") ?? 300;

        List<Transform> all = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t != null && t.gameObject.scene.IsValid()).ToList();
        Transform root = all.FirstOrDefault(t => PathOf(t) == path)
                         ?? all.FirstOrDefault(t => PathOf(t).EndsWith("/" + path, StringComparison.Ordinal))
                         ?? all.FirstOrDefault(t => t.name == path);
        if (root == null)
        {
            throw new ArgumentException($"no loaded object at '{path}'");
        }

        int count = 0;
        return Json(new { path = PathOf(root), tree = Node(root, depth, maxNodes, ref count), nodes = count });
    }

    private static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent)
        {
            path = p.name + "/" + path;
        }

        return path;
    }

    private static object Node(Transform t, int depth, int maxNodes, ref int count)
    {
        count++;
        RectTransform rect = t as RectTransform;
        TMP_Text text = t.GetComponent<TMP_Text>();
        Image image = t.GetComponent<Image>();
        Selectable selectable = t.GetComponent<Selectable>();
        List<object> children = null;
        if (depth > 0)
        {
            children = new List<object>();
            for (int i = 0; i < t.childCount && count < maxNodes; i++)
            {
                children.Add(Node(t.GetChild(i), depth - 1, maxNodes, ref count));
            }
        }

        return new
        {
            name = t.name,
            active = t.gameObject.activeSelf,
            components = t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name).ToList(),
            rect = rect == null ? null : new
            {
                anchorMin = V(rect.anchorMin), anchorMax = V(rect.anchorMax), pivot = V(rect.pivot),
                pos = V(rect.anchoredPosition), size = V(rect.sizeDelta), scale = rect.localScale.x,
            },
            text = text == null ? null : new
            {
                value = text.text, font = text.font != null ? text.font.name : null, size = text.fontSize, color = "#" + ColorUtility.ToHtmlStringRGBA(text.color),
                align = text.alignment.ToString(), style = text.fontStyle.ToString(), autoSize = text.enableAutoSizing,
            },
            image = image == null ? null : new
            {
                sprite = image.sprite != null ? image.sprite.name : null, color = "#" + ColorUtility.ToHtmlStringRGBA(image.color), type = image.type.ToString(),
                raycast = image.raycastTarget,
            },
            selectable = selectable == null ? null : new { selectable.interactable, transition = selectable.transition.ToString(), navigation = selectable.navigation.mode.ToString() },
            childCount = t.childCount,
            children,
        };
    }

    private static string V(Vector2 v) => $"{v.x:0.##},{v.y:0.##}";
}
