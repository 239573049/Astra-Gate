using System.ComponentModel;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>
/// A model's detail page (web <c>ModelDetailPage</c>): the working copy of the saved model (<see cref="Form"/> against <see cref="Saved"/>) and what the
/// page does with it. A refetch — after saving, or an invalidation — replaces both.
/// </summary>
public sealed class ModelDetailPage : PageViewModel
{
    /// <summary>The zone dates are shown in; null is the machine's. The visual tests pin it to UTC like the web capture.</summary>
    public static TimeZoneInfo? DisplayZone { get; set; }

    private readonly PageContext _ctx;
    private readonly Query<ModelDetailDto> _model;

    /// <summary>Builds the page for the model id in <paramref name="param"/>.</summary>
    public ModelDetailPage(PageContext context, string? param) : base(AppRoute.ModelDetail, param, context)
    {
        _ctx = context;
        _model = ModelQueries.DetailQuery(context.Queries, context.Api, Id);
        PriceKeys = ModelQueries.PriceKeysQuery(context.Queries, context.Api);
        Observe(_model);
        Observe(PriceKeys);
        Load();
    }

    /// <summary>The model id (the route parameter, not escaped).</summary>
    public string Id => Param ?? "";

    /// <summary>The price-key query (the choices of the "add price" sheet).</summary>
    public Query<List<PriceKeyInfo>> PriceKeys { get; }

    /// <summary>The model as last loaded; null until then.</summary>
    public ModelDetailDto? Detail { get; private set; }

    /// <summary>The saved state of the form.</summary>
    public ModelForm? Saved { get; private set; }

    /// <summary>The working copy the user edits.</summary>
    public ModelForm? Form { get; private set; }

    /// <summary>Counts how often the form was replaced as a whole (a load, Revert): the view starts its inputs afresh.</summary>
    public int Version { get; private set; }

    /// <summary>A save is running.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>Whether the working copy differs from the saved one.</summary>
    public bool IsDirty => Form is not null && Saved is not null && Form.IsDirty(Saved);

    /// <inheritdoc />
    public override bool HoldsUnsavedWork => IsDirty;

    /// <summary>The model failed to load and nothing is shown.</summary>
    public bool IsError => Detail is null && _model.IsError;

    /// <summary>The load failure's message.</summary>
    public string? ErrorText => _model.Error?.Message;

    /// <inheritdoc />
    /// <remarks>While loading the model id stands in: the shell's <c>--smoke</c> check wants a title the moment a page is built.</remarks>
    public override string Title => Detail?.DisplayName ?? (IsError ? Loc.T("nav.models") : Id);

    /// <inheritdoc />
    public override string? Subtitle => Detail is { } m ? ModelDetailText.Subtitle(m, Loc.Language, DisplayZone) : null;

    /// <summary>Applies an edit to the working copy.</summary>
    public void Edit(Func<ModelForm, ModelForm> change)
    {
        if (Form is null) return;
        Form = change(Form);
        OnPropertyChanged(nameof(Form));
    }

    /// <summary>Drops the edits.</summary>
    public void Revert()
    {
        Form = Saved;
        Version++;
        OnPropertyChanged(nameof(Form));
    }

    /// <summary>Saves the working copy (<c>PUT /api/models/{id}</c>); a toast says whether it worked.</summary>
    public async Task SaveAsync()
    {
        if (Form is null || IsSaving) return;
        IsSaving = true;
        OnPropertyChanged(nameof(IsSaving));
        await TryAsync(async () =>
        {
            await _ctx.Api.PutAsync<ModelInput, ModelDto>(ModelCatalog.DetailPath(Id), Form.ToInput());
            ModelQueries.Invalidate(_ctx.Queries, Id);
            _ctx.Feedback.Success(Loc.T("common.saved"));
        });
        IsSaving = false;
        OnPropertyChanged(nameof(IsSaving));
    }

    /// <summary>Restores one seeded field to its catalog value (<c>POST …/reset-field</c>).</summary>
    public Task ResetFieldAsync(string field) => TryAsync(async () =>
    {
        await _ctx.Api.PostAsync(ModelCatalog.DetailPath(Id) + "/reset-field", new ResetFieldInput(field));
        ModelQueries.Invalidate(_ctx.Queries, Id);
        _ctx.Feedback.Info(Loc.T("models.fieldReset"));
    });

    /// <summary>Deletes the model and goes back to the catalog; a failure is the confirm control's to show.</summary>
    public async Task DeleteAsync()
    {
        await _ctx.Api.DeleteAsync(ModelCatalog.DetailPath(Id));
        ModelQueries.Invalidate(_ctx.Queries);
        _ctx.Navigator.Navigate("Models");
    }

    /// <summary>Deletes one provider price; a failure is the confirm control's to show.</summary>
    public async Task DeletePriceAsync(string priceKey)
    {
        await _ctx.Api.DeleteAsync(ModelCatalog.DetailPath(Id) + "/prices/" + ApiClient.Enc(priceKey));
        ModelQueries.Invalidate(_ctx.Queries, Id);
    }

    /// <inheritdoc />
    protected override void OnActivated()
    {
        // The shared query outlives the page: listen only while it is shown, and catch up with what arrived meanwhile.
        _model.PropertyChanged += OnModelChanged;
        OnModelChanged(null, null);
    }

    /// <inheritdoc />
    protected override void OnDeactivated() => _model.PropertyChanged -= OnModelChanged;

    private async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            _ctx.Feedback.Error(e.Message);
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs? e)
    {
        Load();
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
    }

    private void Load()
    {
        if (!_model.HasData || _model.Data is not { } data || ReferenceEquals(data, Detail)) return;
        Detail = data;
        Form = Saved = ModelForm.From(data);
        Version++;
        OnPropertyChanged(nameof(Detail));
    }
}
