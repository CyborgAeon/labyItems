namespace labyItems.Models.Items;

public sealed record ItemSection(string Name, string Blurb, string Banner, Func<Page> CreatePage);
