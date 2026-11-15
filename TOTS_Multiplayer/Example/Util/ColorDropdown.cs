using System;
using UnityEngine;
using UnityEngine.UI;

public class ColorDropdown : Dropdown
{
    public event Action<Color> OnColorChanged = delegate { };
    
    public Color[] Colors;


    protected override void Awake()
    {
        base.Awake();
        
        // Ensure the dropdown options are populated with colors
        options.Clear();
        for (int i = 0; i < Colors.Length; i++)
        {
            OptionData option = new OptionData
            {
                text = "",
                image = null // You can set an image if you have one
            };
            options.Add(option);
        }
        
        onValueChanged.AddListener(OnColorSelected);
        OnColorSelected(-1);
    }

    private void OnColorSelected(int arg0)
    {
        GetComponent<Image>().color = SelectedColor;
        OnColorChanged?.Invoke(SelectedColor);
    }

    public Color SelectedColor
    {
        get
        {
            return Colors[value];
        }
        set
        {
            int index = System.Array.IndexOf(Colors, value);
            if (index >= 0)
            {
                value = Colors[index];
            }
        }
    }
}