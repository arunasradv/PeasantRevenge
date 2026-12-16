using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using static PeasantRevenge.Common;

namespace PeasantRevenge
{

    /// <summary>
    /// Issue for notable peasant in the village
    /// TODO: issue for town notable or governor.
    /// </summary>
    internal class NotableWantRevengeIssueBehavior : CampaignBehaviorBase
    {
        public class NotableWantRevengeIssueTypeDefiner : SaveableTypeDefiner
        {
            public NotableWantRevengeIssueTypeDefiner() : base(8269866)
            {
            }

            protected override void DefineClassTypes()
            {
                base.AddClassDefinition(typeof(NotableWantRevengeIssue), 1);
                base.AddClassDefinition(typeof(NotableWantRevengeQuest), 2);
            }

            // protected override void DefineEnumTypes()
            // {
            //     AddEnumDefinition(typeof(Common.event_status), 3);
            // }
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnCheckForIssueEvent.AddNonSerializedListener(this, new Action<Hero>(this.OnCheckForIssue));
            CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnGameLoadedEvent);
        }

        public override void SyncData(IDataStore dataStore)
        {

        }

        private void OnGameLoadedEvent(CampaignGameStarter campaignGameStarter)
        {
            //TODO: Add 'start' dialogues for lords
        }
        // TODO: If raider is player, the quest should autostart, but now I do not know how to run multiple issues

        private bool ConditionsHold(Hero issueGiver)
        {
            if (issueGiver != null &&
                issueGiver.HomeSettlement != null &&
                issueGiver.HomeSettlement.IsVillage &&
                issueGiver.HomeSettlement.LastAttackerParty != null &&
                issueGiver.IsRuralNotable &&
                !CfgParser.hero_trait_list_condition(issueGiver, _cfg.values.peasantRevengerExcludeTrait, out string parseerror) &&
                issueGiver.HomeSettlement.Village != null &&
                issueGiver.HomeSettlement.Village.Bound != null &&
                issueGiver.HomeSettlement.Village.Bound.Town != null &&
                issueGiver.HomeSettlement.Village.Bound.Town.Security <= 99f)
            {
                log($"Condition hold {issueGiver.Name} of {issueGiver.HomeSettlement.Name}");
                return true;
            }
            else
            {
#if false
                if (issueGiver == null)
                {
                    log($"issueGiver is null");
                }
                else
                {
                    if (issueGiver.HomeSettlement == null)
                    {
                        log($"{issueGiver.Name} issueGiver.HomeSettlement is null");
                    }
                    else
                    {
                        if (issueGiver.HomeSettlement.IsVillage == false)
                        {
                            log($"{issueGiver.Name}  issueGiver.HomeSettlement.IsVillage is false");
                        }
                        else
                        {
                            if (issueGiver.HomeSettlement.LastAttackerParty == null)
                            {
                                log($"{issueGiver.Name}  issueGiver.HomeSettlement.LastAttackerParty is null");
                            }
                            else
                            {
                                if (CfgParser.hero_trait_list_condition(issueGiver, _cfg.values.peasantRevengerExcludeTrait, out string parseerror2))
                                {
                                    log($"{issueGiver.Name} issueGiver has excluded trait");
                                }
                                else
                                {
                                    if (issueGiver.HomeSettlement.Village == null)
                                    {
                                        log($"{issueGiver.Name} issueGiver.HomeSettlement.Village is null");
                                    }
                                    else
                                    {
                                        if (issueGiver.HomeSettlement.Village.Bound == null)
                                        {
                                            log($"{issueGiver.Name} issueGiver.HomeSettlement.Village.Bound is null");
                                        }
                                        else
                                        {
                                            if (issueGiver.HomeSettlement.Village.Bound.Town == null)
                                            {
                                                log($"{issueGiver.Name} issueGiver.HomeSettlement.Village.Bound.Town is null");
                                            }
                                            else
                                            {
                                                if (issueGiver.HomeSettlement.Village.Bound.Town.Security > 99f)
                                                {
                                                    log($"{issueGiver.Name} issueGiver.HomeSettlement.Village.Bound.Town.Security is {issueGiver.HomeSettlement.Village.Bound.Town.Security}, which is > 99f");
                                                }
                                            }
                                        }
                                    }
                                }

                            }
                        }
                    }
                }
#endif
            }

            return false;
        }

        private void OnCheckForIssue(Hero hero)
        {

            if (hero == null)
            {
                return;
            }

            if (this.ConditionsHold(hero))
            {
                Campaign.Current.IssueManager.AddPotentialIssueData(
                    hero,
                    new PotentialIssueData(new PotentialIssueData.StartIssueDelegate(
                        this.OnStartIssue),
                        typeof(NotableWantRevengeIssue),
                    IssueBase.IssueFrequency.VeryCommon, null));
            }
            else
            {
                Campaign.Current.IssueManager.AddPotentialIssueData(
                    hero,
                    new PotentialIssueData(typeof(NotableWantRevengeIssue),
                    IssueBase.IssueFrequency.VeryCommon));
            }
        }

        private IssueBase OnStartIssue(in PotentialIssueData pid, Hero issueOwner)
        {
            return new NotableWantRevengeIssue(issueOwner);
        }

    }
}
