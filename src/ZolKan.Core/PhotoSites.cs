namespace ZolKan.Core;

/// <summary>The only sites product photos may come from. The importer checks it and so does the browser.</summary>
public static class PhotoSites
{
    public static readonly string[] Hosts =
        ["images.openfoodfacts.org", "images.openbeautyfacts.org", "images.openproductsfacts.org", "images.openpetfoodfacts.org"];
}
