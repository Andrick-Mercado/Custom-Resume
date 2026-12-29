using CustomResume.Library.Domain;
using Microsoft.AspNetCore.Components;

namespace CustomResume.Library.Application.Components.Editor;

/// <summary>One of the editor's forms. It shows <see cref="Data"/> and changes it only through <see cref="Edit"/>.</summary>
public abstract class EditorForm : ComponentBase
{
    [Parameter, EditorRequired] public WebsiteDatabaseData Data { get; set; }

    /// <summary>Saves an edit as one undo step. False when it could not be saved, which the user has been told.</summary>
    [Parameter, EditorRequired] public Func<Action<WebsiteDatabaseData>, Task<bool>> Edit { get; set; }
}
