using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using FlowDesk.Models;

namespace FlowDesk.ViewModels;

/// <summary>One square in the calendar.</summary>
public sealed partial class DayCell : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public required DateTime Date { get; init; }
    public required int Order { get; init; }
    public required IReadOnlyList<int> Minutes { get; init; }
    public required bool GoalMet { get; init; }
    public required string Description { get; init; }
    public bool IsPast => Date <= DateTime.Today;
    public string Label => Date == DateTime.Today ? "Today" : Date.Day.ToString();
}

/// <summary>One session in the day list. Changing the name saves it.</summary>
public sealed class SessionRow(SessionRecord record, Action save) : ObservableObject
{
    public SessionRecord Record { get; } = record;
    public string MinutesText => $"{Record.ActualMinutes} min";

    public string Name
    {
        get => Record.TaskName;
        set
        {
            var name = string.IsNullOrWhiteSpace(value) ? "Focus session" : value.Trim();
            if (name != Record.TaskName)
            {
                Record.TaskName = name;
                save();
            }

            OnPropertyChanged();
        }
    }

    public string Detail
    {
        get
        {
            var time = Record.StartedAt is { } start && start.Date == Record.CompletedAt.Date
                ? $"{start:HH:mm} to {Record.CompletedAt:HH:mm}"
                : $"Finished {Record.CompletedAt:HH:mm}";
            return Record.StoppedEarly ? $"{time}, stopped early ({Record.PlannedMinutes} planned)" : time;
        }
    }
}

public sealed record TaskTotal(string Name, string Time, double Share);
