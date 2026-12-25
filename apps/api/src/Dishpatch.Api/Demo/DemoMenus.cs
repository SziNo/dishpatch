namespace Dishpatch.Api.Demo;

/// <summary>
/// The twelve demo restaurants. Three are open day and night, so there is always somewhere to order
/// from; one never takes orders, so the "closed" case can always be seen.
/// </summary>
internal static class DemoMenus
{
    public sealed record Plan(
        string Slug,
        string Name,
        string Cuisine,
        string Description,
        int DeliveryMinutes,
        int PreparationSeconds,
        TimeOnly Opens,
        TimeOnly Closes,
        IReadOnlyList<DayOfWeek> ClosedOn,
        IReadOnlyList<Section> Menu,
        bool AcceptingOrders = true);

    /// <summary>A category, with the price range of its dishes.</summary>
    public sealed record Section(string Name, int MinCents, int MaxCents, IReadOnlyList<string> Dishes);

    public static IReadOnlyList<Plan> All { get; } =
    [
        new(
            "bistro", "Example Bistro", "French", "Small plates and slow sauces.",
            DeliveryMinutes: 35, PreparationSeconds: 45,
            new TimeOnly(11, 0), new TimeOnly(22, 0), [DayOfWeek.Monday],
            [
                new("Starters", 550, 950, ["Onion Soup", "Leek Tart", "Goat Cheese Salad"]),
                new("Mains", 1350, 2200, ["Beef Stew", "Duck Leg", "Mushroom Risotto"]),
                new("Desserts", 500, 800, ["Lemon Tart", "Chocolate Mousse"]),
            ]),
        new(
            "trattoria", "Example Trattoria", "Italian", "Fresh pasta, made in the morning.",
            DeliveryMinutes: 30, PreparationSeconds: 30,
            new TimeOnly(11, 30), new TimeOnly(23, 0), [],
            [
                new("Pasta", 950, 1600, ["Tomato Rigatoni", "Seafood Linguine", "Spinach Ravioli", "Lasagne"]),
                new("Pizza", 900, 1500, ["Pizza Margherita", "Pizza with Ham", "Four Cheese Pizza"]),
                new("Desserts", 450, 700, ["Tiramisu", "Panna Cotta"]),
            ]),
        new(
            "sushi", "Example Sushi Bar", "Japanese", "Rolls and bowls, cut to order.",
            DeliveryMinutes: 40, PreparationSeconds: 50,
            new TimeOnly(12, 0), new TimeOnly(22, 30), [DayOfWeek.Tuesday],
            [
                new("Rolls", 700, 1400, ["Salmon Roll", "Cucumber Roll", "Tuna Roll"]),
                new("Bowls", 1100, 1700, ["Chicken Teriyaki Bowl", "Tofu Bowl"]),
                new("Sides", 300, 600, ["Miso Soup", "Edamame"]),
            ]),
        new(
            "curry-house", "Example Curry House", "Indian", "Mild, medium, or brave.",
            DeliveryMinutes: 35, PreparationSeconds: 40,
            new TimeOnly(12, 0), new TimeOnly(23, 0), [],
            [
                new("Curries", 1050, 1650, ["Butter Chicken", "Lamb Curry", "Chickpea Curry", "Lentil Dal"]),
                new("Breads", 250, 450, ["Naan", "Garlic Naan"]),
                new("Drinks", 300, 500, ["Mango Lassi", "Spiced Tea"]),
            ]),
        new(
            "taqueria", "Example Taqueria", "Mexican", "Tacos until late.",
            DeliveryMinutes: 25, PreparationSeconds: 20,
            new TimeOnly(11, 0), new TimeOnly(2, 0), [],
            [
                new("Tacos", 350, 600, ["Beef Taco", "Fish Taco", "Bean Taco"]),
                new("Burritos", 850, 1250, ["Chicken Burrito", "Vegetable Burrito"]),
                new("Sides", 300, 550, ["Guacamole", "Corn Chips"]),
            ]),
        new(
            "night-grill", "Example Night Grill", "Burgers", "Open day and night.",
            DeliveryMinutes: 25, PreparationSeconds: 20,
            new TimeOnly(0, 0), new TimeOnly(0, 0), [],
            [
                new("Burgers", 850, 1450, ["Classic Burger", "Cheeseburger", "Bean Burger"]),
                new("Sides", 300, 550, ["Fries", "Onion Rings"]),
                new("Drinks", 250, 450, ["Lemonade", "Cola"]),
            ]),
        new(
            "noodle-bar", "Example Noodle Bar", "Chinese", "Hand-pulled noodles, open day and night.",
            DeliveryMinutes: 30, PreparationSeconds: 25,
            new TimeOnly(0, 0), new TimeOnly(0, 0), [],
            [
                new("Noodles", 850, 1400, ["Beef Noodle Soup", "Sesame Noodles", "Fried Noodles"]),
                new("Dumplings", 600, 950, ["Pork Dumplings", "Vegetable Dumplings"]),
                new("Drinks", 250, 450, ["Green Tea", "Plum Juice"]),
            ]),
        new(
            "corner-deli", "Example Corner Deli", "Sandwiches", "Quick, simple, open day and night.",
            DeliveryMinutes: 20, PreparationSeconds: 10,
            new TimeOnly(0, 0), new TimeOnly(0, 0), [],
            [
                new("Sandwiches", 550, 950, ["Ham Sandwich", "Egg Sandwich", "Grilled Cheese"]),
                new("Salads", 650, 1000, ["Green Salad", "Potato Salad"]),
                new("Drinks", 250, 400, ["Iced Tea", "Apple Juice"]),
            ]),
        new(
            "goulash-house", "Example Goulash House", "Hungarian", "Big pots, small tables.",
            DeliveryMinutes: 40, PreparationSeconds: 60,
            new TimeOnly(11, 0), new TimeOnly(21, 0), [DayOfWeek.Sunday],
            [
                new("Soups", 650, 1050, ["Goulash Soup", "Fisherman's Soup"]),
                new("Mains", 1150, 1850, ["Chicken Paprikash", "Stuffed Cabbage", "Fried Cheese"]),
                new("Desserts", 450, 750, ["Poppy Seed Pancake", "Cottage Cheese Dumplings"]),
            ]),
        new(
            "green-kitchen", "Example Green Kitchen", "Vegan", "Everything from plants.",
            DeliveryMinutes: 30, PreparationSeconds: 30,
            new TimeOnly(10, 0), new TimeOnly(21, 0), [],
            [
                new("Bowls", 950, 1450, ["Falafel Bowl", "Quinoa Bowl", "Roast Vegetable Bowl"]),
                new("Soups", 500, 800, ["Pumpkin Soup", "Pea Soup"]),
                new("Juices", 350, 600, ["Carrot Juice", "Beetroot Juice"]),
            ]),
        new(
            "pancake-room", "Example Pancake Room", "Breakfast", "Breakfast until the afternoon.",
            DeliveryMinutes: 25, PreparationSeconds: 15,
            new TimeOnly(7, 0), new TimeOnly(15, 0), [],
            [
                new("Pancakes", 600, 1000, ["Blueberry Pancakes", "Banana Pancakes", "Cheese Pancakes"]),
                new("Eggs", 550, 900, ["Omelette", "Eggs on Toast"]),
                new("Drinks", 250, 450, ["Coffee", "Hot Chocolate"]),
            ]),
        new(
            "smokehouse", "Example Smokehouse", "Barbecue", "Closed for repairs: takes no orders for now.",
            DeliveryMinutes: 45, PreparationSeconds: 90,
            new TimeOnly(12, 0), new TimeOnly(22, 0), [],
            [
                new("Meats", 1350, 2300, ["Smoked Brisket", "Pork Ribs", "Smoked Chicken"]),
                new("Sides", 350, 650, ["Coleslaw", "Baked Beans"]),
                new("Desserts", 450, 700, ["Apple Pie"]),
            ],
            AcceptingOrders: false),
    ];
}
