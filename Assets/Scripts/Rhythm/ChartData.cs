using System;
using System.Collections.Generic;

// Serialized chart format, read straight from the JSON TextAsset by JsonUtility.
// Field names must match the JSON keys exactly.

[Serializable]
public class Chart
{
    public double bpm;
    public double offset; // seconds into the music where beat 0 falls (optional; 0 = the very start)
    public List<Recipe> recipes = new();
    public List<Order> orders = new();
}

// a series of action steps that make up a dish
[Serializable]
public class Recipe
{
    public string name;
    public List<Step> steps = new();
}

// an individual action step within a recipe
[Serializable]
public class Step
{
    public string action; // parsed into ActionType at load
    public double beat;   // relative to the start of the order
    public double length; // beats; hold actions (stir) only. 0 = use the loader's default hold length
    public string direction; // swipe actions only: "left" (toward the pot) or "right" (toward the plating station)
}

// a recipe placed in time within a song
[Serializable]
public class Order
{
    public string recipe; // matches Recipe.name
    public double beat;   // absolute beat in the song
}
