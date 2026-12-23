namespace KittyKart.Core;

/// <summary>The looks from KittyList, so the same drawing code works here.</summary>
public enum Coat
{
    OrangeTabby, Tuxedo, Calico, Siamese, Grey, Snow, Void, Cream,
    Bunny, Lizard,
    Chocolate, Lilac, Strawberry,
    CocoaBunny, GreyBunny, PinkBunny, NightBunny,
    BlueLizard, PurpleLizard, PinkLizard, NightLizard,
    GalaxyKitty, GalaxyBunny, GalaxyLizard,
    Matcha,
}
public enum Accessory { None, Bow, BellCollar, Scarf, FlowerCrown, TinyCrown }

public static class Labels
{
    public static readonly Coat[] Bunnies = [Coat.Bunny, Coat.CocoaBunny, Coat.GreyBunny, Coat.PinkBunny, Coat.NightBunny, Coat.GalaxyBunny];
    public static readonly Coat[] Lizards = [Coat.Lizard, Coat.BlueLizard, Coat.PurpleLizard, Coat.PinkLizard, Coat.NightLizard, Coat.GalaxyLizard];
}
