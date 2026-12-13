using System;
using System.Collections.Generic;
using UnityEngine;

// Converts a JSON chart (recipes + orders) into the runtime Song used by the Conductor.
public static class ChartLoader
{
    // length given to a hold action (stir) whose step leaves "length" out
    public const double DefaultHoldBeats = 2;

    // returns null if the chart can't be used at all
    public static Song Load(TextAsset file)
    {
        if (file == null)
        {
            Debug.LogError("ChartLoader: no chart file assigned");
            return null;
        }

        Chart chart = JsonUtility.FromJson<Chart>(file.text);
        if (chart == null || chart.bpm <= 0)
        {
            Debug.LogError($"{file.name}: chart is missing or has a non-positive bpm");
            return null;
        }

        // recipe lookup by name (JsonUtility can't read dictionaries, so build one here)
        var recipes = new Dictionary<string, Recipe>();
        foreach (Recipe r in chart.recipes)
        {
            if (string.IsNullOrEmpty(r.name))
                Debug.LogError($"{file.name}: recipe with no name, skipping");
            else if (!recipes.TryAdd(r.name, r))
                Debug.LogError($"{file.name}: duplicate recipe '{r.name}', keeping the first");
        }

        double spb = 60.0 / chart.bpm;
        var song = new Song { bpm = chart.bpm, offset = chart.offset };
        var warnedRecipes = new HashSet<string>(); // recipes already warned about (once each, not per order)

        // one ticket per order; its notes are the recipe's steps offset by the order's beat
        foreach (Order order in chart.orders)
        {
            if (order.recipe == null || !recipes.TryGetValue(order.recipe, out Recipe recipe))
            {
                Debug.LogError($"{file.name}: order at beat {order.beat} uses unknown recipe '{order.recipe}', skipping");
                continue;
            }

            Ticket ticket = BuildTicket(recipe, order.beat, spb, file.name, warnedRecipes);
            if (ticket == null)
            {
                Debug.LogWarning($"{file.name}: order at beat {order.beat} ('{recipe.name}') has no valid steps, skipping");
                continue;
            }

            song.tickets.Add(ticket);
            song.notes.AddRange(ticket.notes);
        }

        // sort by when the first note actually plays (a recipe may not start at its step beat 0)
        song.tickets.Sort((a, b) => a.startTime.CompareTo(b.startTime));
        for (int i = 0; i < song.tickets.Count; i++)
        {
            Ticket t = song.tickets[i];
            t.id = i + 1;

            // the one-active-ticket UI assumes orders don't overlap; catch charting mistakes
            if (i > 0 && t.startTime <= song.tickets[i - 1].endTime)
                Debug.LogWarning($"{file.name}: order {t.id} ('{t.recipe.name}') overlaps the previous ticket");
        }

        song.notes.Sort(ByTime);
        return song;
    }

    // the ticket for one order of `recipe` starting at `orderBeat`, with its notes (null if no step is usable).
    // Problems are logged against `source`; a recipe is warned about not being servable once per `warnedRecipes`
    // (null = don't warn). The Conductor's AddOrder uses this too, for orders added while a song plays.
    public static Ticket BuildTicket(Recipe recipe, double orderBeat, double spb, string source, HashSet<string> warnedRecipes)
    {
        var ticket = new Ticket { recipe = recipe };
        foreach (Step step in recipe.steps)
        {
            // IsDefined rejects numeric strings like "7" that TryParse would accept
            if (!Enum.TryParse(step.action, true, out ActionType type) || !Enum.IsDefined(typeof(ActionType), type))
            {
                Debug.LogError($"{source}: unknown action '{step.action}' in recipe '{recipe.name}', skipping step");
                continue;
            }

            double beat = orderBeat + step.beat;
            double length = 0;
            if (type.IsHold())
            {
                length = step.length;
                if (length <= 0)
                {
                    Debug.LogWarning($"{source}: '{step.action}' at beat {step.beat} in recipe '{recipe.name}' has no length, using {DefaultHoldBeats} beats");
                    length = DefaultHoldBeats;
                }
            }
            else if (step.length > 0)
            {
                Debug.LogWarning($"{source}: '{step.action}' in recipe '{recipe.name}' isn't a hold action, ignoring its length");
            }

            SwipeDirection direction = SwipeDirection.None;
            if (type.IsSwipe())
            {
                if (!TryParseDirection(step.direction, out direction))
                {
                    Debug.LogError($"{source}: '{step.action}' at beat {step.beat} in recipe '{recipe.name}' needs \"direction\": \"left\" or \"right\", skipping step");
                    continue;
                }
            }
            else if (!string.IsNullOrEmpty(step.direction))
            {
                Debug.LogWarning($"{source}: '{step.action}' in recipe '{recipe.name}' isn't a swipe action, ignoring its direction");
            }

            double endBeat = beat + length;
            ticket.notes.Add(new Note
            {
                type = type,
                beat = beat, time = beat * spb,
                endBeat = endBeat, endTime = endBeat * spb,
                direction = direction,
                ticket = ticket,
            });
        }

        if (ticket.notes.Count == 0) return null;

        ticket.notes.Sort(ByTime);
        ticket.startTime = ticket.notes[0].time;
        ticket.endTime = 0;
        foreach (Note n in ticket.notes) ticket.endTime = Math.Max(ticket.endTime, n.endTime); // a hold can outlast later taps

        ticket.FindFinish();
        if (ticket.serve == ServeKind.None && warnedRecipes != null && warnedRecipes.Add(recipe.name))
            Debug.LogWarning($"{source}: recipe '{recipe.name}' should end with a flick (soup recipe) or a smack (plated recipe); its orders won't be served");
        return ticket;
    }

    static int ByTime(Note a, Note b) => a.time.CompareTo(b.time);

    static bool TryParseDirection(string text, out SwipeDirection direction)
    {
        direction = SwipeDirection.None;
        switch (text?.Trim().ToLowerInvariant())
        {
            case "left": direction = SwipeDirection.Left; return true;
            case "right": direction = SwipeDirection.Right; return true;
            default: return false;
        }
    }
}
