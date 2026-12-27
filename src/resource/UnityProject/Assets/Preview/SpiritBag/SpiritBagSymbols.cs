#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public abstract partial class SpiritDetailPreview
    {
        // Preview symbols for stats, tabs and the default passive.
        static readonly string[] Marks={
            "12 21 3 12 2 7 5 4 9 4 12 7 15 4 19 4 22 7 21 12 12 21",
            "3 21 8 16;4 12 12 20;7 14 15 5 22 2 19 9 10 17",
            "12 2 21 6 20 15 17 19 12 22 7 19 4 15 3 6 12 2;12 7 12 16",
            "12 2 20 12 12 22 4 12 12 2;12 9 12 15;9 12 15 12",
            "3 19 7 10 14 5 22 4 20 13 15 18 8 18;3 22 15 12",
            "2 21 22 21;4 19 4 10 8 10 8 19;10 19 10 3 14 3 14 19;16 19 16 7 20 7 20 19",
            "3 7 12 4 18 19 9 22 3 7;15 4 21 5 20 18;8 11 12 13;11 10 9 14",
            "12 2 21 7 16 13 15 20 12 22 9 20 8 13 3 7 12 2;8 8 12 12 16 8;12 12 12 18",
            "2 12 7 7 12 5 17 7 22 12 17 17 12 19 7 17 2 12;12 8 15 12 12 16 9 12 12 8"
        };
        public Sprite Glyph(int number)
        {
            string key="Symbol"+number;
            if(images.TryGetValue(key,out var cached))return cached;
            return SymbolPath(key,Marks[number],number<Tones.Length?Tones[number]:Gold);
        }

    }
}
#endif
