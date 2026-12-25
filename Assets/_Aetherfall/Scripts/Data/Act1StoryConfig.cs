// Every name and line of story in Act I, in one place: change a title, a town or a speech here and nothing else needs touching.
// Ids (board ids, chamber ids, strongbox ids) are saved in games and must not change; only the words may.
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public static class Act1StoryConfig
    {
        public const string Title = "Act I · The Road to Highcairn";
        public const string Overworld = "The Frontier Road", SmallTown = "Willowmere", LargeTown = "Highcairn", Tavern = "The Boar and Bone";

        /// <summary>What a new campaign is told as it sets foot on the road.</summary>
        public const string Opening = "A carter is shouting on the road ahead. Willowmere lies west, Highcairn east across the river.";

        /// <summary>One of the five camps: what it is called, who leads it, and what its strongbox is worth.</summary>
        public sealed class Camp
        {
            public string chamber, strongbox, name, seal, boon;
            public string leader, role, motive, bestApproach, secret;
            public Persona Persona() => new Persona
            {
                role = role, disposition = "wary", patience = 3, maxPatience = 3, motive = motive, bestApproach = bestApproach, secret = secret,
            };
        }

        public static readonly Camp[] Camps =
        {
            new Camp
            {
                chamber = "camp_bridge", strongbox = "cache_bridge", name = "Redford Toll", seal = "the Toll Writ",
                boon = "Highcairn's gate opens to whoever carries it.",
                leader = "Toll-Captain Brask", role = "Master of the bridge toll", motive = "Wants to be paid and gone before the town sends soldiers",
                bestApproach = "intimidate", secret = "The writ in our strongbox opens Highcairn's gate. There's a shallow ford upriver too.",
            },
            new Camp
            {
                chamber = "camp_goblin", strongbox = "cache_goblin", name = "Rattlefen Scrap-Fort", seal = "the Tunnel Map",
                boon = "Hidden doors in the cellars under the tavern are marked on it.",
                leader = "Nettle-King Ruk", role = "Self-crowned chief of the scrap-fort", motive = "Loves his crown more than any fight",
                bestApproach = "deceive", secret = "Ruk has a map! Old tunnels under the big tavern, doors nobody sees.",
            },
            new Camp
            {
                chamber = "camp_tower", strongbox = "cache_tower", name = "Crowwatch", seal = "the Watch Signet",
                boon = "Highcairn's wardens honour it at the gate.",
                leader = "Sergeant Varro", role = "Deserter who holds the old watchtower", motive = "Wants his soldiers alive and unhanged",
                bestApproach = "persuade", secret = "I kept the captain's signet. The gate wardens at Highcairn still obey it.",
            },
            new Camp
            {
                chamber = "camp_quarry", strongbox = "cache_quarry", name = "Greystone Quarry", seal = "the Sapper's Notes",
                boon = "The traps laid in the cellars are written down in them.",
                leader = "Warboss Gorrak", role = "Leader of the quarry warband", motive = "Will not waste warriors on people who cannot pay",
                bestApproach = "intimidate", secret = "Old quarrymen set the traps below the tavern. Their notes are in my chest.",
            },
            new Camp
            {
                chamber = "camp_ash", strongbox = "cache_ash", name = "The Boundary Stones", seal = "the Ash Censer",
                boon = "The braziers that ward the Warden below burn weaker.",
                leader = "Cinder-Priest Ysolde", role = "Keeper of the ash rite at the stones", motive = "Begins to doubt the Warden will reward anyone",
                bestApproach = "persuade", secret = "Take the censer from the stones and the Warden's braziers will gutter.",
            },
        };

        // ---- Willowmere ----
        public const string CarterName = "Perrin the Carter";
        public const string CarterLead = "Goblins had my load. Their scrap-fort is north-west. Sellswords talk of five camps between here and Highcairn.";
        public const string ReeveName = "Reeve Oswin";
        public const string ReeveLead = "Highcairn bars its gate. Bring a writ from Redford Toll, a signet from Crowwatch, or win over the warden.";
        public const string ProvisionerName = "Maud Tanner";
        public const string ProvisionerLead = "Help yourselves at the stall. And watch the woods: bands roam between the road and the river.";
        public const string HealerName = "Brother Anselm";
        public const string HealerLead = "Lie down on the cot and I'll see to your wounds. The stones to the south-east smoke at night.";

        // ---- Highcairn ----
        public const string WardenName = "Gate Warden Hale";
        public const string WardenRole = "Keeper of Highcairn's east gate";
        public const string WardenMotive = "Lets nobody in who might bring the camps' trouble with them";
        public const string WardenSecret = "Very well, you're through. The Boar and Bone has a cellar you'll want to hear about.";
        public const string MerchantName = "Sella the Trader";
        public const string MerchantLead = "Take what you need for the dark. Everyone who goes down under the Boar and Bone does.";
        public const string CaptainName = "Captain Ines Ward";
        public const string CaptainLead = "Something under the tavern woke in the storm. Bramwell is keeping it shut.";
        public const string PriestessName = "Sister Elowen";
        public const string PriestessLead = "The Warden's braziers feed his ward. Put them out before you strike him.";
    }
}
