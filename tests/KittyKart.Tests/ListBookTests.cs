using KittyKart.Core;

namespace KittyKart.Tests;

public class ListBookTests
{
    private readonly ListBook book = new();
    private readonly List<CartEntry> open = [new() { RecipeId = 1, Quantity = 5, Made = 2 }];

    [Fact]
    public void SwitchingKeepsEveryListAndItsProgress()
    {
        this.book.StartNew(this.open, "Raid food");
        Assert.Empty(this.open);
        Cart.Add(this.open, 9, 90, 3);
        this.book.Open(this.open, this.book.Others.Single());
        Assert.Equal((ListBook.FirstName, 1u, 2), (this.book.Name, this.open.Single().RecipeId, this.open.Single().Made));
        this.book.Open(this.open, this.book.Others.Single());
        Assert.Equal(("Raid food", 9u), (this.book.Name, this.open.Single().RecipeId));
        Assert.Equal(ListBook.FirstName, Assert.Single(this.book.Others).Name);
    }

    [Fact]
    public void NamesNeverClashAndAreNeverEmpty()
    {
        this.book.StartNew(this.open, "  ");
        Assert.Equal("My list (2)", this.book.Name);
        this.book.Rename("my LIST");
        Assert.Equal("my LIST (2)", this.book.Name);
        this.book.Rename(new string('a', 99));
        Assert.Equal(ListBook.LongestName, this.book.Name.Length);
        this.book.StartNew(this.open, "Empty lists aren't kept");
        Assert.Single(this.book.Others);
    }

    [Fact]
    public void DeletingOpensTheLastOneOrAFreshOne()
    {
        this.book.StartNew(this.open, "Second");
        Cart.Add(this.open, 9, 90, 3);
        this.book.DeleteOpen(this.open);
        Assert.Equal((ListBook.FirstName, 1u), (this.book.Name, this.open.Single().RecipeId));
        this.book.DeleteOpen(this.open);
        Assert.Empty(this.open);
        Assert.Equal(ListBook.FirstName, this.book.Name);
    }

    [Fact]
    public void KeepsWhatsLeftOfASharedListOnce()
    {
        CartEntry[] shared = [new() { RecipeId = 1, Quantity = 5, Made = 5 }, new() { RecipeId = 2, Quantity = 4, Made = 1 }];
        Assert.True(this.book.KeepCopy("Shared ABCD-2345", shared));
        shared[1].Made = 3;
        Assert.True(this.book.KeepCopy("Shared ABCD-2345", shared));
        var copy = Assert.Single(this.book.Others);
        Assert.Equal((2u, 1), (copy.Entries.Single().RecipeId, copy.Entries.Single().Remaining));
        shared[1].Made = 4;
        Assert.False(this.book.KeepCopy("Shared ABCD-2345", shared));
        Assert.Single(this.book.Others);
        Assert.Single(this.open);
    }
}
