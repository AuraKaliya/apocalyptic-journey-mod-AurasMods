using System;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>Optional editor for the provider's own mode. Core owns the persisted draft and submission.</summary>
    public interface IOpeningPanel
    {
        ViewComponent Render(OpeningPanelState state);
        OpeningPanelChange Input(ViewAction action);
        void Reset();
    }
    public sealed class OpeningPanelState
    {
        public OpeningForm Form { get; }
        public OpeningSelection Draft { get; }
        public int Step { get; }
        public bool Waiting { get; }
        public bool CanQuery { get; }
        public string Notice { get; }
        internal OpeningPanelState(OpeningForm form,OpeningSelection draft,int step,bool waiting,string notice,bool canQuery=false)
        {Form=form;Draft=draft;Step=step;Waiting=waiting;Notice=notice;CanQuery=waiting&&canQuery;}
    }
    public enum OpeningPanelCommand { Refresh, Edit, Submit, Collapse, Query }
    public sealed class OpeningPanelChange
    {
        public OpeningPanelCommand Command { get; }
        public OpeningSelection? Draft { get; }
        public int Step { get; }
        public OpeningPanelChange(OpeningPanelCommand command,OpeningSelection? draft=null,int step=0)
        {Command=command;Draft=draft;Step=step;}
    }
}
