using System;
using System.Collections.Generic;
using UnityEngine;

// The songs the player can pick from in the song select menu, each with one chart per difficulty.
// Add a song: put its music and charts in Assets/Songs/<Song>/, then add an entry here.
// Create with: Assets > Create > Chop Hop > Song Library
[CreateAssetMenu(fileName = "SongLibrary", menuName = "Chop Hop/Song Library")]
public class SongLibrary : ScriptableObject
{
    [Serializable]
    public class Difficulty
    {
        public string name = "Normal";
        [Tooltip("The chart (JSON) played at this difficulty.")]
        public TextAsset chart;
        [Tooltip("Shown under the difficulty buttons, e.g. \"On-beat chops, long stirs\".")]
        public string description = "";
        public Color color = Color.white;
    }

    [Serializable]
    public class Entry
    {
        public string title = "Song";
        public string artist = "";
        public AudioClip music;
        public List<Difficulty> difficulties = new();
    }

    public List<Entry> songs = new();
}
