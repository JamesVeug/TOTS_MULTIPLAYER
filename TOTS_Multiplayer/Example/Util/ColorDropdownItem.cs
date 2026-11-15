using System;
using UnityEngine;
using UnityEngine.UI;

public class ColorDropdownItem : MonoBehaviour
{
    public Toggle Image;
    
    private void Start()
    {
        // Get what element i am in the list
        int siblingIndex = transform.GetSiblingIndex() - 1;
        
        // Get the color from the sibling index
        ColorDropdown dropdown = GetComponentInParent<ColorDropdown>();
        var block = Image.colors;
        block.normalColor = dropdown.Colors[siblingIndex];
        Image.colors = block;
    }
}