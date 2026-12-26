namespace StarterApp.Application.Data;

// Which record this request's saves took from which version to which. A page that saves one part of a record learns from it whether its own save was the only
// change, and so whether a form still open on another part may go on: a version that moved for any other reason is somebody else's change.
public sealed class RecordVersions
{
    public const string Header = "Record-Versions";

    // A save that touches more records than a page could have open says nothing, and the page's other forms are then refused, never let through.
    private const int Most = 50;

    private readonly List<string> _moves = [];

    public void Moved(object id, uint? from, uint to) => _moves.Add(string.Create(CultureInfo.InvariantCulture, $"{id}:{from}:{to}"));

    public string? HeaderValue => _moves.Count is 0 or > Most ? null : string.Join(',', _moves);
}
