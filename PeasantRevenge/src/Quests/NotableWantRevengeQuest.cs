using Helpers;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.BarterSystem;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Conversation.Persuasion;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using static PeasantRevenge.Common;
using TaleWorlds.TwoDimension;
namespace PeasantRevenge
{
    //TODO: FIX Quests are not added to the same village again after previous quest completion.
    //TODO: FIX Because CurrentSettlement in IssueBase class is requested by OnSettlementOwnerChanged() it crashes. (FIXED)
    // Any method that is calling it will crash the game.
    public class NotableWantRevengeQuest : QuestBase
    {
        [SaveableField(1)]
        private Settlement _targetSettlement; // The raided village

        [SaveableField(2)]
        private Hero _targetHero; // Hero who raided the village

        [SaveableField(3)]
        private JournalLog _startQuestLog;

        [SaveableField(4)]
        private CampaignTime _questGiverTravelStart;

        [SaveableField(5)]
        private Hero _accusedHeroByTargetHero; // Hero who got accused of the crime by _targetHero   

        [SaveableField(6)]
        private MobileParty _revengerParty; // Party of the quest giver (does not contain the noble) who is traveling to the target hero     

        [SaveableField(7)]
        private Clan _revengerClan; // Clan of the quest giver (does not contain the noble) who is traveling to the target hero

        [SaveableField(8)]
        private Hero _revengerHero; //hero who travels and care for the revenge

        [SaveableField(9)]
        private string _prevFailRevengeCapturerHeroNames; // Hero name who captured the raider of the village. Used to tell the revenger, if the criminal was captured by different hero.

        List<event_status> _status = new List<event_status>(); // Temporary status during dialog.
        //private event_status pr_event_status = event_status.none;

        //[SaveableField(17)]
        PersuasionTask _task;

        private const string revengerPartyNameStart = "Revenger_";

        protected DialogFlow NotCapturedRaiderDialogFlow;
        protected DialogFlow PlayerAccuseHeroPersuasionDialogFlow;
        protected DialogFlow PlayerDiscussRevengerDemandsDialogFlow;
        protected DialogFlow PlayerDiscussNotGuiltyProofDialogFlow;

        public NotableWantRevengeQuest(string questId, Hero questGiver, CampaignTime duration, int rewardGold,
            Settlement targetSettlement, Hero targetRaider) : base(questId, questGiver, duration, rewardGold)
        {
            this._targetSettlement = targetSettlement;
            this._targetHero = targetRaider;
            this._revengerParty = CreateNotableRelativeParty(base.QuestGiver);
            base.AddTrackedObject(_revengerHero);
            //base.AddTrackedObject(base.QuestGiver);
            if (this._targetHero != null && _targetHero.IsHumanPlayerCharacter == false)
            {
                base.AddTrackedObject(this._targetHero);
            }
            this.SetDialogs();
            base.InitializeQuestOnCreation();
        }

        public override TextObject Title
        {
            get
            {
                TextObject textObject = new TextObject("{=*}{QUEST_GIVER.NAME}'s revenge", null);
                Helpers.StringHelpers.SetCharacterProperties("QUEST_GIVER", base.QuestGiver.CharacterObject, textObject, false);
                return textObject;
            }
        }

        public override bool IsRemainingTimeHidden
        {
            get
            {
                return false;
            }
        }
        protected override void HourlyTick()
        {
            RevengerTravelProgress();
        }

        public override string SpecialQuestType => "NotableWantRevenge";

        protected override void InitializeQuestOnGameLoad()
        {
            this.SetDialogs();
            log($"InitializeQuestOnGameLoad: {base.QuestGiver.Name} revenge quest loaded. Target settlement: {this._targetSettlement?.Name}, target hero: {this._targetHero?.Name}");
        }

        protected override void RegisterEvents()
        {
            CampaignEvents.HeroPrisonerTaken.AddNonSerializedListener(this, HeroPrisonerTaken);
            CampaignEvents.HeroPrisonerReleased.AddNonSerializedListener(this, HeroPrisonerReleased);
            CampaignEvents.VillageBeingRaided.AddNonSerializedListener(this, VillageBeingRaided);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, ConversationEnded);
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, QuestCompleted);
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this, OnSiegeEventStarted);
        }

        private void OnSiegeEventStarted(SiegeEvent siegeEvent)
        {
            if (!siegeEvent.BesiegedSettlement.BoundVillages.Where(x => x.Name == this.QuestGiver.HomeSettlement.Name).IsEmpty())
            {
                _disband_revenger_party();
            }
        }

        private void QuestCompleted(QuestBase quest, QuestCompleteDetails is_success)
        {
            if (quest == this)
            {
                _disband_revenger_party();
                if (_revengerParty != null)
                {
                    DestroyPartyAction.ApplyForDisbanding(
                        _revengerParty,
                        _revengerParty.HomeSettlement);
                }

                if (_revengerClan != null)
                {
                    DestroyClanAction.Apply(_revengerClan);
                    _revengerClan = null;
                }

                if (_prevFailRevengeCapturerHeroNames != null)
                {
                    _prevFailRevengeCapturerHeroNames = null;
                }
            }
        }

        private void CheckLog()
        {
            if (base.JournalEntries != null)
            {
                if (base.JournalEntries.Last().LogText.Equals(IssueCancelText))
                {
                    CompleteQuestWithCancelConsequences();
                }
                else if (base.JournalEntries.Last().LogText.Equals(IssueSuccessText))
                {
                    CompleteQuestWithSuccessConsequences();
                }
                else if (base.JournalEntries.Last().LogText.Equals(IssueFailText))
                {
                    CompleteQuestWithFailConsequences();
                }
                else if (base.JournalEntries.Last().LogText.Equals(IssueBetrayText))
                {
                    CompleteQuestWithBetrayConsequences();
                }
            }
        }

        private void ConversationEnded(IEnumerable<CharacterObject> obj)
        {
            CheckLog();
        }

        private void VillageBeingRaided(Village village)
        {
            //if(this._targetSettlement.Village.Bound.BoundVillages.Any((x)=>(x.StringId.Equals(village.StringId))))
            //    return;

            if (village.Settlement.LastAttackerParty == null || village.Settlement.LastAttackerParty.Party.LeaderHero == null)
                return;

            if (this._targetHero == null) //TODO: add list of raiders , so quest could be updated with new raiders.
            {
                this._targetHero = village.Settlement.LastAttackerParty.Party.LeaderHero;
                AddHeroToQuestLog(this._targetHero);
            }
        }

        private void HeroPrisonerReleased(Hero prisoner, PartyBase party, IFaction faction, EndCaptivityDetail detail, bool showNotification)
        {
            if (UpdateJournalProgress(prisoner, 0))
            {
                RevengerStopTraveling();
            }
        }

        private void HeroPrisonerTaken(PartyBase party, Hero prisoner)
        {
            if (UpdateJournalProgress(prisoner, 1))
            {
                if (string.IsNullOrEmpty(_prevFailRevengeCapturerHeroNames) == false)
                {
                    if (party.LeaderHero != null)
                    {
                        if (_prevFailRevengeCapturerHeroNames.Contains(party.LeaderHero.GetName().ToString()))
                        {
                            log($"Revenger will ignore {party.LeaderHero.GetName()}.");
                            return; //Preventing revenger to travel to the heroes who do not support the revenge.
                        }
                    }
                }

                RevengerTravelStartCounter();

            }
        }

        protected TextObject IssueOwnerTravelReturningLogText
        {
            get
            {
                return new TextObject("{=*}Revenger is returning home.", null);
            }
        }

        protected TextObject IssueOwnerTravelStartLogText
        {
            get
            {
                return new TextObject("{=*}Revenger will learn about raiders capture soon.", null);
            }
        }
        protected TextObject IssueOwnerTravelingLogText
        {
            get
            {
                return new TextObject("{=*}Revenger is traveling.", null);
            }
        }

        protected TextObject IssueOwnerTravelCriminalKilledLogText
        {
            get
            {
                return new TextObject("{=*}The criminal has been killed.", null);
            }
        }

        protected TextObject IssueOwnerTravelCriminalDodgedTheRevengerLogText
        {
            get
            {
                return new TextObject("{=*}The criminal has been saved.", null);
            }
        }

        protected TextObject IssueCancelText
        {
            get { return new TextObject("{=*}You canceled the quest."); }
        }

        protected TextObject IssueSuccessText
        {
            get { return new TextObject("{=*}You successfully completed the quest."); }
        }

        protected TextObject IssueFailText
        {
            get { return new TextObject("{=*}You failed the quest."); }
        }

        protected TextObject IssueBetrayText
        {
            get { return new TextObject("{=*}You betrayed someone and completed the quest."); }
        }

        protected TextObject IssueAICompletedTheQuestText
        {
            get { return new TextObject("{=*}Revenger completed the quest."); }
        }

        protected TextObject IssuePartialSuccessText
        {
            get { return new TextObject("{=*}You succeeded in proving your case."); }
        }

        protected TextObject IssuePartialFailText
        {
            get { return new TextObject("{=*}You failed to prove your case."); }
        }

        protected TextObject IssueProofAskedText
        {
            get { return new TextObject("{=*}{HERO.LINK} asked you to prove your innocence."); }
        }

        protected TextObject IssueRevengerIsCapturedText
        {
            get { return new TextObject("{=*}Revenger {HERO.LINK} has been captured."); }
        }

        protected TextObject IssueRevengerIsFreeText
        {
            get { return new TextObject("{=*}Revenger {HERO.LINK} is free."); }
        }

        protected TextObject IssueRevengerWaitNextCaptureText
        {
            get { return new TextObject("{=*}Revenger left {HERO.LINK}, and is waiting for another opportunity."); }
        }

        public static bool HeroIsPlayersPrisoner(Hero hero)
        {
            if (hero == null)
            {
                return false;
            }
            else
            {
                return Hero.MainHero.PartyBelongedTo?.Party?.PrisonerHeroes?.Contains(hero.CharacterObject) ?? false;
            }
        }

        public static bool PlayerIsHeroPrisoner(Hero hero)
        {
            if (hero == null)
            {
                return false;
            }
            else
            {
                return hero.PartyBelongedTo?.Party?.PrisonerHeroes?.Contains(Hero.MainHero.CharacterObject) ?? false;
            }
        }

        private int _get_reparation_value()
        {
            int ReparationsScaleToSettlementHearts = 5;

            return (int)(base.QuestGiver.HomeSettlement.Village.Hearth * ReparationsScaleToSettlementHearts);
        }

        private void RevengerTravelStartCounter()
        {
            float duration_of_message = 3f;

            if (_revengerParty != null)
            {
                duration_of_message += _revengerParty.Position.Distance(this._targetHero.PartyBelongedToAsPrisoner.Position);
            }
            else if (_revengerHero != null && _revengerHero.IsAlive)
            {
                duration_of_message += _revengerHero.HomeSettlement.Position.Distance(this._targetHero.PartyBelongedToAsPrisoner.Position);
            }

            _questGiverTravelStart = CampaignTime.HoursFromNow(duration_of_message); // TODO: Make travel start day dependant on how far raider has been captured from settlement. 
            if (!base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelStartLogText))
            {
                base.AddLog(IssueOwnerTravelStartLogText);
            }
        }

        private void RevengerStopTraveling()
        {
            if (_revengerParty != null)
            {
                if (!base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelReturningLogText))
                {
                    base.AddLog(IssueOwnerTravelReturningLogText);
                }

                _revengerParty.IgnoreForHours(2f);
                _revengerParty.SetMoveGoToSettlement(_targetSettlement, MobileParty.NavigationType.Default, false);
            }
        }

        private void CheckStatus()
        {
            if (_status.Contains(event_status.none))
            {

            }
            else if (_status.Contains(event_status.clan_paid) ||
            _status.Contains(event_status.accused_hero_paid) ||
            _status.Contains(event_status.accused_hero_killed) ||
             _status.Contains(event_status.criminal_paid) ||
              _status.Contains(event_status.criminal_killed) ||
               _status.Contains(event_status.kingdom_paid))
            {

                base.RemoveTrackedObject(this._targetHero);
                //this._targetHero = null; // seting to null may be wrong.
                //base.AddLog(IssueSuccessText); //Letting the player to get to the peasant and complete the quest.
            }
            else if (_status.Contains(event_status.party_denied) ||
             _status.Contains(event_status.clan_denied) ||
             _status.Contains(event_status.kingdom_denied) ||
             _status.Contains(event_status.clan_leader_no_decision) ||
             _status.Contains(event_status.notable_killed) ||
             _status.Contains(event_status.notable_interrupted))

            {
                base.AddLog(IssueFailText);
            }
            else
            {

            }
        }

        private void RevengerTravelProgress()
        {
            if (_questGiverTravelStart == null)
            {
                return;
            }

            check_revenger_party_not_active();

            check_if_revenger_needs_to_travel();

            if (_questGiverTravelStart.IsPast)
            {
                if (this._targetHero != null &&
                    this._targetHero.PartyBelongedToAsPrisoner != null &&
                    this._targetHero.PartyBelongedToAsPrisoner.MobileParty != null)
                {
                    if (_status == null) //After game load it is null.
                    {
                        _status = new List<event_status>();
                    }

                    if (_status.IsEmpty())// Has not reached any conclusion yet, so revenger want to move to target.
                    {
                        RevengerPartyMoveNearTarget(this._targetHero.PartyBelongedToAsPrisoner.MobileParty);
                    }

                    if (HeroIsPlayersPrisoner(this._targetHero)) // Player has captured the target hero as prisoner - criminal.
                    {
                        //_start_conversation(this._targetRaider,base.QuestGiver); // wait until player start conversation
                    }
                    else if (this._targetHero.IsHumanPlayerCharacter) // Player is the target hero captured as prisoner by AI hero.
                    {
                        if (base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelingLogText))
                        {
                            if (string.IsNullOrEmpty(_prevFailRevengeCapturerHeroNames) == false)
                            {
                                if (_prevFailRevengeCapturerHeroNames.Contains(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.LeaderHero.GetName().ToString()))
                                {
                                    log($"Revenger wait change of the capturer party.");
                                    return;
                                }
                            }

                            // Remember to Add new task after dialogue is completed.
                            _start_conversation(Hero.MainHero, this._targetHero.PartyBelongedToAsPrisoner.LeaderHero);
                        }

                        if (base.JournalEntries.Last().LogText.Equals(IssuePartialSuccessText))
                        {
                            //let the revenger to follow the hero until the prisoner is released.
                        }
                    }
                    else // Target hero is AI and is other AI prisoner.
                    {
                        //TODO: add dialog when player tries to talk to the prisoner, when prisoner is still captured by AI - create "Betray revenger branch"
                        if (_revengerParty != null)
                        {
                            if (_revengerParty.Position.Distance(this._targetHero.PartyBelongedToAsPrisoner.Position) < 4f) // QuestGiver arrived at prisoner apturer party
                            {
                                if (base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelingLogText))
                                {
                                    // TODO: here AI deals with peasants revenge
                                    _status = HeroProcessRevengerDemands();
                                    // TODO: if quest is not finished, need to add checks of _status, so revenger will know that he had revenged and will not repeat the traveling
                                    CheckStatus();

                                    if (base.QuestGiver != null && base.QuestGiver.IsAlive && _revengerHero != null && _revengerHero.IsAlive && _revengerParty != null)
                                    {
                                        RevengerStopTraveling();
                                    }
                                    else
                                    {

                                    }

                                    CheckLog();
                                }
                            }
                        }
                        else
                        {
                            log($"revenger party is null {base.QuestGiver.Name}, while {_targetHero.Name} is prisoner.");
                        }
                    }
                }
                else
                {
                    if (base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelReturningLogText))
                    {
                        if (_revengerParty != null && _revengerHero != null)
                        {
                            if (_revengerParty.Position.Distance(base.QuestGiver.HomeSettlement.Position) < 2f)
                            {
                                if (_revengerHero.StayingInSettlement != base.QuestGiver.HomeSettlement)
                                {
                                    _disband_revenger_party();
                                }
                            }
                        }
                    }
                    else
                    {
                        if (this._targetHero != null)
                        {
                            if (this._targetHero.IsAlive == false)
                            {
                                //base.AddLog(IssueOwnerTravelReturningLogText);
                                //TODO: target is dead, revenger my go for another target.
                                //Do not return to willage (cannot access the dialog so quest is stuck.)
                                //Maybe should just add cancel the quest.
                            }

                            if (this._targetHero.IsHumanPlayerCharacter)
                            {
                                if (this._targetHero.IsPrisoner)
                                {
                                    if (this._targetHero.PartyBelongedToAsPrisoner != null && this._targetHero.PartyBelongedToAsPrisoner.MobileParty == null)
                                    {
                                        if (this._targetHero.CurrentSettlement != null)
                                        {
                                            if (_revengerParty != null && _revengerHero != null)
                                            {
                                                if (_revengerParty.CurrentSettlement != null)
                                                {
                                                    if (_revengerParty.CurrentSettlement == this._targetHero.CurrentSettlement)
                                                    {
                                                        //TODO: case where targetHero is prisoner in the settlement and talk directly with revenger
                                                        //TODO: case where hero comes to the settlement and cares of the revenge
                                                        //TODO: fix dialog start, if player refuses to talk to the revenger

                                                        if (base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelingLogText))
                                                        {
#if false
                                                            // Remember to Add new task after dialogue is completed.                                                      
                                                            CampaignMapConversation.OpenConversation(
                                                            new ConversationCharacterData(Hero.MainHero.CharacterObject, null, false, false, false, false, false, false),
                                                            new ConversationCharacterData(_revengerHero.CharacterObject, null, false, false, false, false, false, false));
#endif
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            else
                            {
                                //TODO: prisoner in the settlement is the AI
                            }
                        }
                    }
                }
            }
            else
            {
                //Revenger is on travel delay
            }

            print_revenger_status();
            revenger_party_status();
            print_other_status();
        }

        private void check_if_revenger_needs_to_travel()
        {
            if (_questGiverTravelStart.IsPast)
            {
                if (this._targetHero != null && this._targetHero.IsPrisoner && this._targetHero.IsAlive)
                {


                    if (_revengerParty == null)
                    {
                        _revengerParty = CreateNotableRelativeParty(base.QuestGiver);
                    }
                    else
                    {

                    }

                    if (_revengerParty != null)
                    {
                        if (!base.JournalEntries.Last().LogText.Equals(IssueOwnerTravelingLogText))
                        {
                            if (this._targetHero.PartyBelongedToAsPrisoner != null)
                            {
                                if (this._targetHero.PartyBelongedToAsPrisoner.MobileParty != null)
                                {
                                    _revengerParty.SetMoveEscortParty(this._targetHero.PartyBelongedToAsPrisoner.MobileParty, MobileParty.NavigationType.All, false);
                                    base.AddLog(IssueOwnerTravelingLogText);
                                }
                                else
                                {
                                    if (this._targetHero.CurrentSettlement != null)
                                    {
                                        log($"Moving to the settlement (1) {this._targetHero.CurrentSettlement.Name}");
                                        _revengerParty.SetMoveGoToSettlement(this._targetHero.CurrentSettlement, MobileParty.NavigationType.All, false);
                                        base.AddLog(IssueOwnerTravelingLogText);
                                    }
                                    else
                                    {
                                        log("Cannot set revenger to move to target hero.");
                                    }
                                }
                            }
                            else
                            {
                                if (this._targetHero.CurrentSettlement != null)
                                {
                                    log($"Moving to the settlement (2) {this._targetHero.CurrentSettlement.Name}");
                                    _revengerParty.SetMoveGoToSettlement(this._targetHero.CurrentSettlement, MobileParty.NavigationType.All, false);
                                    base.AddLog(IssueOwnerTravelingLogText);
                                }
                                else
                                {
                                    log("Cannot set revenger to move to target hero.");
                                }
                            }
                        }
                        else
                        {
                            float distance = this._targetHero.GetCampaignPosition().Distance(_revengerParty.GetPosition2D);
                            log($"Revenger distance to {this._targetHero.Name} is {(int)distance} ");

                            if (this._targetHero.PartyBelongedToAsPrisoner != null)
                            {
                                if (this._targetHero.PartyBelongedToAsPrisoner.MobileParty == null)
                                {
                                    if (this._targetHero.IsPrisoner)
                                    {
                                        if (this._targetHero.CurrentSettlement != null)
                                        {
                                            log($"Moving to the settlement (3) {this._targetHero.CurrentSettlement.Name}");
                                            _revengerParty.SetMoveGoToSettlement(this._targetHero.CurrentSettlement, MobileParty.NavigationType.All, false);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                //Revenger is on travel delay
            }
        }

        private void check_revenger_party_not_active()
        {
            if (_revengerParty != null)
            {
                if (_revengerParty.IsActive == false) // party is disbanded
                {
                    if (_revengerParty.CurrentSettlement == null)
                    {
                        _revengerParty = null;
                    }
                }
            }
        }

        private void print_other_status()
        {
            if (_questGiverTravelStart.IsPast)
            {
                log($"_questGiverTravelStart is past.");
            }
        }

        private void revenger_party_status()
        {
            if (_revengerParty != null)
            {
                if (_revengerParty.IsDisbanding == false)
                {
                    log($"_revengerParty: visible {_revengerParty.IsVisible}; active {_revengerParty.IsActive};");

                    if (_revengerParty.CurrentSettlement != null)
                    {
                        log($"current settlement {_revengerParty.CurrentSettlement.Name}");
                    }
                }
                else
                {
                    log($"_revengerParty is disbanding.");
                }

            }
            else
            {
                log($"_revengerParty is null {base.QuestGiver.Name}");
            }
        }

        private void print_revenger_status()
        {
            if (_revengerHero != null)
            {
                if (_revengerHero.IsAlive == false)
                {
                    log($"revenger is dead, but not null {base.QuestGiver.Name}");

                    if (_revengerParty.IsMoving)
                    {
                        log($"revenger is moving");
                    }

                    if (_revengerParty.IsEngaging)
                    {
                        log($"revenger is engaging");
                    }
                }

                if (_revengerHero.CurrentSettlement != null)
                {
                    log($"revenger is in {_revengerHero.CurrentSettlement.Name}");
                }

            }
            else
            {
                log($"revenger is null {base.QuestGiver.Name}");
            }
        }

        private int GetReparationValue()
        {
            int reparation = (int)(base.QuestGiver.HomeSettlement.Village.Hearth * _cfg.values.ReparationsScaleToSettlementHearts);

            return reparation;
        }

        private bool AIwillMakeNoDecisionDueConflict(Hero hero)
        {
            bool traits_and_relations_with_criminal = CheckConditions(hero, this._targetHero, _cfg.values.ai.lordWillNotKillBothAccusedHeroAndCriminalLordDueConflict);

            bool for_criminal = traits_and_relations_with_criminal;

            bool traits_and_relations_with_accused = CheckConditions(hero, this._accusedHeroByTargetHero, _cfg.values.ai.lordWillNotKillBothAccusedHeroAndCriminalLordDueConflict);

            bool for_accused = traits_and_relations_with_accused;

            bool decision = for_accused && for_criminal;

            return decision;
        }

        private List<Hero> GetHeroSuportersWhoCouldSaveVictim(Hero victim, int goldNeeded)
        {
            List<Hero> list = new List<Hero>();

            if (victim.Clan != null)
            {
                if (!string.IsNullOrEmpty(_cfg.values.log_file_name))
                {
                    log($"Saver Check in Clan:");
                    foreach (Hero x in victim.Clan.Heroes)
                    {
                        if (x.IsAlive)
                        {
                            bool age_con = x.Age >= _cfg.values.criminalHeroFromClanSuporterMinimumAge;
                            bool money_con = CanAffordToSpendMoney(x, goldNeeded, _cfg.values.ai.lordWillAffordPartOfHisSavingsToPayForFavor);
                            bool relations_min_con = x.GetRelation(victim) >= _cfg.values.criminalHeroFromClanSuporterMinimumRelation;
                            bool relations_set_con = CheckConditions(x, victim, _cfg.values.ai.lordWillAffordToHelpTheCriminalAlly);
                            bool child_cond = (x.Children.Contains(victim) || (victim.Children.Contains(x) && x.Age >= _cfg.values.criminalHeroFromClanSuporterMinimumAge)) &&
                                               CheckConditions(x, victim, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal);
                            bool friend_con = x.IsFriend(victim) && CheckConditions(x, victim, _cfg.values.ai.lordIfFriendsWillHelpTheCriminal);
                            bool not_enemy_con = !x.IsEnemy(victim);
                            bool have_gold = x.Gold >= goldNeeded;
                            if (age_con)
                            {
                                log($"Gold {Convert.ToInt32(have_gold)}\tGoldAvailable {Convert.ToInt32(money_con)}\tRelationsMin {Convert.ToInt32(relations_min_con)}\tRelationsCanHelp {Convert.ToInt32(relations_set_con)}\tRelative {Convert.ToInt32(child_cond)}\tFriend {Convert.ToInt32(friend_con)}\tNotEnemy {Convert.ToInt32(not_enemy_con)}\t{x.Name}");
                            }
                        }
                    }
                }

                list.AddRange(victim.Clan.Heroes.Where((x) =>
                  //x != victim && // can save self         
                  x.IsAlive &&
                  x.Age >= _cfg.values.criminalHeroFromClanSuporterMinimumAge &&
                  CanAffordToSpendMoney(x, goldNeeded, _cfg.values.ai.lordWillAffordPartOfHisSavingsToPayForFavor) &&
                  !x.IsEnemy(victim) &&
                  x.GetRelation(victim) >= _cfg.values.criminalHeroFromClanSuporterMinimumRelation && //this will block all lesser relations
                 (
                   CheckConditions(x, victim, _cfg.values.ai.lordWillAffordToHelpTheCriminalAlly) || // if not relative, friend or clan leader                 
                   x.Children.Contains(victim) || victim.Children.Contains(x) && CheckConditions(x, victim, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal) ||
                   (x.IsFriend(victim) && CheckConditions(x, victim, _cfg.values.ai.lordIfFriendsWillHelpTheCriminal))
                  )).ToList());

                if (_cfg.values.alowKingdomClanToSaveTheCriminal)
                {
                    if (victim.Clan.Kingdom != null && list.IsEmpty())
                    {
                        if (!string.IsNullOrEmpty(_cfg.values.log_file_name))
                        {
                            log($"Saver Check in Kingdom:");
                            foreach (Hero x in victim.Clan.Kingdom.Heroes)
                            {
                                if (x.IsAlive && x.Clan != victim.Clan && x != victim)
                                {
                                    bool age_con = x.Age >= _cfg.values.criminalHeroFromKingdomSuporterMinimumAge;
                                    bool money_con = CanAffordToSpendMoney(x, goldNeeded, _cfg.values.ai.lordWillAffordPartOfHisSavingsToPayForFavor);
                                    bool relations_min_con = x.GetRelation(victim) >= _cfg.values.criminalHeroFromKingdomSuporterMinimumRelation;
                                    bool relations_set_con = CheckConditions(x, victim, _cfg.values.ai.lordWillAffordToHelpTheCriminalAlly);
                                    bool child_cond = (x.Children.Contains(victim) || (victim.Children.Contains(x) && x.Age >= _cfg.values.criminalHeroFromKingdomSuporterMinimumAge)) &&
                                                       CheckConditions(x, victim, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal);
                                    bool friend_con = x.IsFriend(victim) && CheckConditions(x, victim, _cfg.values.ai.lordIfFriendsWillHelpTheCriminal);
                                    bool not_enemy_con = !x.IsEnemy(victim);
                                    bool have_gold = x.Gold >= goldNeeded;
                                    if (age_con)
                                    {
                                        log($"Gold {Convert.ToInt32(have_gold)}\tGoldAvailable {Convert.ToInt32(money_con)}\tRelationsMin {Convert.ToInt32(relations_min_con)}\tRelationsCanHelp {Convert.ToInt32(relations_set_con)}\tRelative {Convert.ToInt32(child_cond)}\tFriend {Convert.ToInt32(friend_con)}\tNotEnemy {Convert.ToInt32(not_enemy_con)}\t{x.Name}");
                                    }
                                }
                            }
                        }

                        list.AddRange(victim.Clan.Kingdom.Heroes.Where((x) =>
                        x.Clan != victim.Clan &&
                        x.IsAlive &&
                        x.Age >= _cfg.values.criminalHeroFromKingdomSuporterMinimumAge &&
                        CanAffordToSpendMoney(x, goldNeeded, _cfg.values.ai.lordWillAffordPartOfHisSavingsToPayForFavor) &&
                        !x.IsEnemy(victim) &&
                        x.GetRelation(victim) >= _cfg.values.criminalHeroFromKingdomSuporterMinimumRelation &&
                        (
                         CheckConditions(x, victim, _cfg.values.ai.lordWillAffordToHelpTheCriminalAlly) ||
                         ((x.Children.Contains(victim) || (victim.Children.Contains(x) && x.Age >= _cfg.values.criminalHeroFromKingdomSuporterMinimumAge)) &&
                         CheckConditions(x, victim, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal)) ||
                         (x.IsFriend(victim) && CheckConditions(x, victim, _cfg.values.ai.lordIfFriendsWillHelpTheCriminal))
                        )).ToList());
                    }
                }
            }

            return list;
        }

        private bool WillLordDemandSupport(Hero receiverHero)
        {
            bool rezult =
                receiverHero.Gold < _cfg.values.lordWillDemandRansomMoneyIfHasLessGoldThan ||
                CfgParser.hero_trait_list_condition(receiverHero, _cfg.values.lordWillAskRansomMoneyIfHasTraits, out string parseerror);
            return rezult;
        }

        private string AIDealWithLordRemains(Hero owner, Hero victim)
        {
            string message = "";
            if (lordWillAbandonTheVictimRemains(owner, victim))
            {
                OnLordRemainsAbandoned(owner);
            }
            else
            {
                float ransomValue = (float)Campaign.Current.Models.RansomValueCalculationModel.PrisonerRansomValue(victim.CharacterObject, null);
                List<Hero> ransomers = GetHeroSuportersWhoCouldPayUnpaidRansom(victim, (int)ransomValue);
                Hero ransomer;

                if (!ransomers.IsEmpty())
                {
                    ransomer = ransomers.GetRandomElementInefficiently();
                    if (ransomer.IsHumanPlayerCharacter)
                    {
                        AcceptRansomRemainsOffer((int)ransomValue, owner, ransomer); //because player related hero death scenes are enabled 
                    }
                    else
                    {
                        if (lordWillDeclineRansomTheVictimRemains(owner, victim))
                        {
                            AddKilledLordsCorpse(victim, owner);
                            OnRansomRemainsOfferDeclined(owner);
                            message = $" {owner.Name} declined to ransom {victim.Name}'s remains.";
                        }
                        else
                        {
                            AcceptRansomRemainsOffer((int)ransomValue, owner, ransomer);
                        }
                    }
                }
            }

            return message;
        }

        private void AcceptRansomRemainsOffer(int ransomValue, Hero hero, Hero ransomer)
        {
            if (hero.PartyBelongedTo == null) return;

            ItemObject lord_body = MBObjectManager.Instance.GetObject<ItemObject>("pr_wrapped_body");
            var items = hero.PartyBelongedTo.ItemRoster;

            if (items.GetItemNumber(lord_body) < 1) return;

            ItemRosterElement item = items.Where((x) => x.EquipmentElement.Item.Name.ToString().Equals("pr_wrapped_body")).FirstOrDefault();

            OnRansomRemainsOfferAccepted(hero);
            GiveItemAction.ApplyForHeroes(hero, ransomer, item);
            GiveGoldAction.ApplyBetweenCharacters(ransomer, hero, ransomValue, false);
        }

        private void DeclineRansomOffer(Hero hero, Hero ransomer)
        {
            OnRansomRemainsOfferDeclined(hero);
            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(ransomer, hero,
                _cfg.values.relationChangeWhenLordDeclinedRansomOfferForCriminalLordRemains, _cfg.values.relationChangeWhenLordDeclinedRansomOfferForCriminalLordRemains != 0);
        }

        private static void AddCorpseToInventory(int count, MobileParty party)
        {
            ItemObject lord_body = MBObjectManager.Instance.GetObject<ItemObject>("pr_wrapped_body");
            var items = party.ItemRoster;
            items.AddToCounts(lord_body, count);
        }

        private void AddKilledLordsCorpse(Hero victim, Hero hero_receiver)
        {
            if (victim != null && !victim.IsAlive)
            {
                if (hero_receiver.PartyBelongedTo != null)
                {
                    AddCorpseToInventory(1, hero_receiver.PartyBelongedTo);
                }
            }
        }

        private bool lordWillDeclineRansomTheVictimRemains(Hero owner, Hero victim)
        {
            return CheckConditions(owner, victim, _cfg.values.ai.lordWillDeclineRansomTheVictimRemains);
        }

        private bool lordWillAbandonTheVictimRemains(Hero owner, Hero victim)
        {
            return CheckConditions(owner, victim, _cfg.values.ai.lordWillAbandonTheVictimRemains);
        }

        private bool WillLordSupportHeroClaim(Hero suporterHero, Hero receiverHero)
        {
            bool rezult = CfgParser.hero_trait_list_condition(suporterHero, _cfg.values.lordWillOfferRansomMoneyIfHasTraits, out string parseerror, receiverHero);

            if (!rezult)
            {
                rezult = MBRandom.RandomInt(0, _cfg.values.lordWillOfferRansomMoneyWithProbabilityIfTraitFails) <= _cfg.values.lordWillOfferRansomMoneyWithProbabilityIfTraitFails;
            }

            return rezult;
        }

        /// <summary>
        /// AI deals with the revenge.
        /// </summary>
        /// <returns> return > event_status.none , if AI proccessed the revenge. event_status.none - if AI is not dealing with it</returns>
        private List<event_status> HeroProcessRevengerDemands()
        {
            List<event_status> status = new List<event_status>();
            List<string> log_message = new List<string>();
            string message = "";
            Hero saver = null;
            Hero ransomer = null;

            bool _the_same_kingdom = this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Kingdom != null ?
            base.QuestGiver.HomeSettlement.OwnerClan.Kingdom != null ?
            base.QuestGiver.HomeSettlement.OwnerClan.Kingdom.Id == this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Kingdom.Id : false : false; // false for settlements or parties without kingdoms

            bool party_relatives_with_criminal_condition = (
            this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Children.Contains(this._targetHero) ||
            this._targetHero.Children.Contains(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner)) &&
            CheckConditions(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._targetHero, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal);
            bool party_help_criminal_con = CheckConditions(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, base.QuestGiver, _cfg.values.ai.lordWillAffordToHelpTheCriminalEnemy);
            bool party_friend_to_criminal_con = this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.IsFriend(this._targetHero);
            bool party_overide_con = CheckConditions(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, base.QuestGiver, _cfg.values.ai.partyLordLetNotableToKillTheCriminalEvenIfOtherConditionsDoNotLet) ||
            this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.IsFriend(base.QuestGiver);
            bool party_let_due_accusations = this._accusedHeroByTargetHero != null ? !AIwillMakeNoDecisionDueConflict(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner) : true;
            bool party_let_revenge_con = (!party_help_criminal_con && !party_friend_to_criminal_con && !party_relatives_with_criminal_condition && party_let_due_accusations) || party_overide_con;

            if (party_let_revenge_con || _cfg.values.alwaysExecuteTheCriminal)
            {
                bool sellement_owner_relatives_with_criminal_condition =
                    (base.QuestGiver.HomeSettlement.Owner.Children.Contains(this._targetHero) ||
                    this._targetHero.Children.Contains(base.QuestGiver.HomeSettlement.Owner)) &&
                    CheckConditions(base.QuestGiver.HomeSettlement.Owner, this._targetHero, _cfg.values.ai.lordIfRelativesWillHelpTheCriminal);

                bool sellement_owner_help_criminal_con = CheckConditions(base.QuestGiver.HomeSettlement.Owner, base.QuestGiver, _cfg.values.ai.lordWillAffordToHelpTheCriminalEnemy);
                bool sellement_owner_friend_to_criminal_con = base.QuestGiver.HomeSettlement.Owner.IsFriend(this._targetHero);
                bool sellement_owner_overide_con = CheckConditions(base.QuestGiver.HomeSettlement.Owner, base.QuestGiver, _cfg.values.ai.settlementLordLetNotableToKillTheCriminalEvenIfOtherConditionsDoNotLet);
                bool sellement_owner_let_due_accusations = this._accusedHeroByTargetHero != null ? !AIwillMakeNoDecisionDueConflict(base.QuestGiver.HomeSettlement.Owner) : true;
                bool sellement_owner_let_revenge_con = (!sellement_owner_help_criminal_con && !sellement_owner_friend_to_criminal_con && !sellement_owner_relatives_with_criminal_condition && sellement_owner_let_due_accusations) || sellement_owner_overide_con;

                if (sellement_owner_let_revenge_con || _cfg.values.alwaysExecuteTheCriminal) //no conflict with settlement leader and peasant or override
                {
                    if (this._targetHero.Gold < GetReparationValue() || sellement_owner_overide_con || party_overide_con)
                    {
                        if (base.QuestGiver.HomeSettlement.OwnerClan == Hero.MainHero.Clan &&
                        _cfg.values.alwwaysReportPeasantRevengeToClanLeader ||
                        (this._targetHero.Clan == Hero.MainHero.Clan) || this._targetHero == Hero.MainHero) //if prisoner is player's companion return to player too (not the same rules as AI) // harcore mode do not allow player to save companion - the same rules like AI
                        {
                            status.Add(event_status.none);
                            goto SkipToEnd;
                        }

                        List<Hero> savers = GetHeroSuportersWhoCouldSaveVictim(this._targetHero, GetReparationValue());


                        if (!savers.IsEmpty())
                        {
                            saver = savers.Where((x) => x.IsHumanPlayerCharacter).IsEmpty() ? savers.GetRandomElementInefficiently() : savers.Where((x) => x.IsHumanPlayerCharacter).First();
                        }

                        if (savers.IsEmpty() || _cfg.values.alwaysExecuteTheCriminal)
                        {
                            #region Unpaid ransom
                            //AI get unpaid RANSOM
                            float ransomValue = (float)Campaign.Current.Models.RansomValueCalculationModel.PrisonerRansomValue(this._targetHero.CharacterObject, null);
                            List<Hero> ransomers = GetHeroSuportersWhoCouldPayUnpaidRansom(this._targetHero, (int)ransomValue); // list who will buy dead body
                            List<Hero> own_clan_ransomers = GetHeroSuportersWhoCouldPayUnpaidRansom(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, (int)ransomValue); // interesting feature: if could get money from kingdom clan?

                            if (ransomers.IsEmpty())
                            {
                                ransomers.AddRange(own_clan_ransomers);
                            }

                            //string ransomstring = "";
                            bool ransom_of_prisoner_is_paid = false;
                            if (!ransomers.IsEmpty())
                            {
                                ransomer = ransomers.GetRandomElementInefficiently();

                                if (!ransomer.IsHumanPlayerCharacter)
                                {
                                    if (WillLordDemandSupport(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner))
                                    {
                                        if (WillLordSupportHeroClaim(ransomer, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner))
                                        {
                                            ransom_of_prisoner_is_paid = true;
                                            GiveGoldAction.ApplyBetweenCharacters(ransomer, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, (int)ransomValue, true);
                                            message += ($" {ransomer.Name} paid to {this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} compensation {ransomValue}. {ransomer.Name} gold is now {ransomer.Gold}.");
                                            saver = ransomer;
                                            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, ransomer, _cfg.values.relationChangeAfterLordPartyGotPaid, false);
                                            status.Add(event_status.ransom_paid_to_party);
                                        }
                                        else
                                        {
                                            message += ($" {ransomer.Name} did not paid {this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} compensation {ransomValue}. {ransomer.Name} gold is now {ransomer.Gold}.");
                                            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, ransomer, _cfg.values.relationChangeAfterLordPartyGotNoReward, false);
                                            status.Add(event_status.ransom_not_paid_to_party);
                                            //does not have money for ransom
                                        }
                                    }
                                    else
                                    {
                                        //Will lord accept ransom if offered ? (not done case)
                                    }
                                }
                                else
                                {
                                    message += $"Player was selected as ransomer of {this._targetHero.Name}. Payment is not implemented.";
                                }
                            }
                            else
                            {//have no ransomer, but execution is go,means that party clan leader allow execution to stisfy peasant demands
                                if (this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner !=
                                    this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Leader)
                                {
                                    if (WillLordDemandSupport(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner))
                                    {
                                        message += $" {this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Leader.Name} does not have ransom money for {this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name}'s asked ransom";
                                        //ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Leader, _cfg.values.relationChangeAfterLordPartyGotNoReward, false);
                                    }
                                }
                            }
                            #endregion

                            if (saver != null)
                            {
                                log_message.Add("{=PRev0045}{SAVER.NAME} paid {REPARATION}{GOLD_ICON} for {PRISONER.NAME}'s head to {EXECUTIONER.NAME}.");
                            }

                            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, base.QuestGiver, _cfg.values.relationChangeWhenLordExecutedTheCriminal, false);

                            if (_cfg.values.allowPeasantToKillLord)
                            {
                                message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} captured and {base.QuestGiver.Name} executed {this._targetHero.Name} because lack {GetReparationValue() - this._targetHero.Gold} gold. Reparation {GetReparationValue()}.";
                                KillCharacterAction.ApplyByExecution(this._targetHero, base.QuestGiver, true, true);

                            }
                            else
                            {
                                message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} captured and executed {this._targetHero.Name} because lack {GetReparationValue() - this._targetHero.Gold} gold. Reparation {GetReparationValue()}.";
                                KillCharacterAction.ApplyByExecution(this._targetHero, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, true, true);
                            }

                            if (ransom_of_prisoner_is_paid == false)
                            {
                                message += AIDealWithLordRemains(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._targetHero);
                            }

                            status.Add(event_status.criminal_killed);

                            #region killing criminal too
                            if (this._accusedHeroByTargetHero != null)
                            {
                                if (CheckConditions(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._accusedHeroByTargetHero, _cfg.values.ai.lordWillKillBothAccusedHeroAndCriminalLord))
                                {
                                    if (_cfg.values.allowPeasantToKillLord)
                                    {
                                        message += $"{base.QuestGiver.Name} executed {this._accusedHeroByTargetHero.Name} too.";
                                        KillCharacterAction.ApplyByExecution(this._accusedHeroByTargetHero, base.QuestGiver, true, true);
                                    }
                                    else
                                    {
                                        message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} executed {this._accusedHeroByTargetHero.Name} too.";
                                        KillCharacterAction.ApplyByExecution(this._accusedHeroByTargetHero, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, true, true);
                                    }

                                    message += AIDealWithLordRemains(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._accusedHeroByTargetHero);

                                    status.Add(event_status.accused_hero_killed);

                                }
                                else
                                {
                                    ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._targetHero,
                                        _cfg.values.relationChangeLordAndCriminalWhenLordExecutedTheAccusedCriminal, false);
                                }
                            }
                            #endregion
                        }
                        else
                        {
                            //Must return here if player refuses to deal with criminal!!!
                            if (saver == null || saver.IsHumanPlayerCharacter)
                            {
                                status.Add(event_status.none);
                            }
                            else
                            {
                                if (CfgParser.hero_trait_list_condition(saver, _cfg.values.lordNotExecuteMessengerTrait, out string trait_name))
                                {//not Kill
                                    GiveGoldAction.ApplyBetweenCharacters(saver, base.QuestGiver, GetReparationValue(), true);
                                    log_message.Add("{=PRev0040}{PARTYOWNER.NAME} did not executed {PRISONER.NAME}, because {SAVER.NAME} paid {REPARATION}{GOLD_ICON}.");
                                    message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} did not executed {this._targetHero.Name}, because {saver.Name} paid {GetReparationValue()} gold. Prisoner gold {this._targetHero.Gold}";
                                    ChangeRelationAction.ApplyRelationChangeBetweenHeroes(saver, this._targetHero, _cfg.values.relationLordAndCriminalChangeWhenLordSavedTheCriminal, false); // because saver have expenses
                                    status.Add(event_status.clan_paid);
                                }
                                else
                                {
                                    if (_cfg.values.allowLordToKillMessenger)
                                    {
                                        log_message.Add("{=PRev0043}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} after {SAVER.NAME} executed the notable peasant {EXECUTIONER.NAME}");
                                        message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} did not executed {this._targetHero.Name}, because {saver.Name} executed peasant messenger {base.QuestGiver.Name}. Saver gold {saver.Gold}. Prisoner gold {this._targetHero.Gold}.";
                                        ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, saver, _cfg.values.relationChangeWhenLordKilledMessenger, false);
                                        KillCharacterAction.ApplyByExecution(base.QuestGiver, saver, true, true);
                                    }
                                    else
                                    {
                                        message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} did not executed {this._targetHero.Name}, and {saver.Name} refused to pay to {base.QuestGiver.Name}. Saver gold {saver.Gold}. Prisoner gold {this._targetHero.Gold}.";
                                        ChangeRelationAction.ApplyRelationChangeBetweenHeroes(base.QuestGiver, saver, _cfg.values.relationChangeWhenCannotPayReparations, false);
                                    }

                                    status.Add(event_status.notable_killed);
                                }
                            }
                        }
                    }
                    else
                    {//Have money, so maybe no kill?

                        if (base.QuestGiver.HomeSettlement.OwnerClan == Hero.MainHero.Clan && _cfg.values.alwwaysReportPeasantRevengeToClanLeader ||
                         (this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan) || this._targetHero.IsHumanPlayerCharacter) // persuede party to always care of peasants ?
                        {
                            status.Add(event_status.none);
                            goto SkipToEnd;
                        }
                        else// ai agreed to pay (here and  player companions as prisoners)
                        {
                            GiveGoldAction.ApplyBetweenCharacters(this._targetHero, base.QuestGiver, GetReparationValue(), true);
                            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, base.QuestGiver, _cfg.values.relationChangeAfterReparationsReceived, false);

                            log_message.Add("{=PRev0041}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} after {PRISONER.NAME} paid {REPARATION}{GOLD_ICON} in reparation");
                            message += $"{this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} did not executed {this._targetHero.Name} because paid reparation of {GetReparationValue()} gold. Savings left {this._targetHero.Gold}";
                            status.Add(event_status.criminal_paid);
                        }
                    }
                }
                else
                {
                    if (base.QuestGiver.HomeSettlement.OwnerClan != Hero.MainHero.Clan)
                    {
                        string condition = "";

                        if (sellement_owner_friend_to_criminal_con) condition += " friend";
                        if (sellement_owner_help_criminal_con) condition += " lordWillAffordToHelpTheCriminal";
                        if (sellement_owner_relatives_with_criminal_condition) condition += " lordIfRelativesWillHelpTheCriminal";
                        if (!sellement_owner_overide_con) condition += "was not over rided by settlementLordLetNotableToKillTheCriminalEvenIfOtherConditionsDoNotLet";
                        if (!sellement_owner_let_due_accusations) condition += "was not over rided by sellement_owner_let_due_accusations";
                        message += $"Settlement owner {base.QuestGiver.HomeSettlement.Owner.Name} refused to support {base.QuestGiver.Name}'s revenge against {this._targetHero.Name}. ({condition})";

                        if (sellement_owner_friend_to_criminal_con)
                        {
                            log_message.Add("{=PRev0047}{SETTLEMENTOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their friendship");
                        }
                        else if (sellement_owner_help_criminal_con)
                        {
                            log_message.Add("{=PRev0056}{SETTLEMENTOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their good relationship");
                        }
                        else if (sellement_owner_relatives_with_criminal_condition)
                        {
                            log_message.Add("{=PRev0057}{SETTLEMENTOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their family bonds.");
                        }
                        else if (!sellement_owner_let_due_accusations)
                        {
                            log_message.Add("{=PRev0104}{SETTLEMENTOWNER.NAME} decided not to execute {PRISONER.NAME} due to conflicting accusations.");
                        }
                        ChangeRelationAction.ApplyRelationChangeBetweenHeroes(base.QuestGiver.HomeSettlement.Owner, base.QuestGiver, _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge, false);
                        ChangeRelationAction.ApplyRelationChangeBetweenHeroes(base.QuestGiver.HomeSettlement.Owner, this._targetHero, -1 * _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge, false);

                    }

                    if (base.QuestGiver.HomeSettlement.OwnerClan == Hero.MainHero.Clan &&
                    this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan &&
                    _cfg.values.alwwaysReportPeasantRevengeToClanLeader)
                    {
                        //ChangeRelationAction.ApplyRelationChangeBetweenHeroes(party.Owner, executioner, _cfg.values.relationChangeWhenLordRefusedToPayReparations, true);
                        status.Add(event_status.none); // start discuss peasant revenge with party lord who refused to kill criminal
                    }
                    else
                    {
                        //ChangeRelationAction.ApplyRelationChangeBetweenHeroes(party.Owner, executioner, _cfg.values.relationChangeWhenLordRefusedToPayReparations, false);
                    }
                    status.Add(event_status.village_denied);
                }
            }
            else
            {
                string condition = "";
                if (party_friend_to_criminal_con) condition += " friend";
                if (party_help_criminal_con) condition += " lordWillAffordToHelpTheCriminal";
                if (party_relatives_with_criminal_condition) condition += " lordIfRelativesWillHelpTheCriminal";
                if (!party_overide_con) condition += "was not over rided by partyLordLetNotableToKillTheCriminalEvenIfOtherConditionsDoNotLet";
                if (!party_let_due_accusations) condition += "was not over rided by  party_let_due_accusations";
                message += $"Party {this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Name} refused to support {base.QuestGiver.Name}'s revenge against {this._targetHero.Name}. ({condition})";

                if (party_friend_to_criminal_con)
                {
                    log_message.Add("{=PRev0044}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their friendship");
                }
                else if (party_help_criminal_con)
                {
                    log_message.Add("{=PRev0058}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their good relationship");
                }
                else if (party_relatives_with_criminal_condition)
                {
                    log_message.Add("{=PRev0059}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} in honor of their family bonds");
                }
                else if (!party_let_due_accusations)
                {
                    log_message.Add("{=PRev0103}{PARTYOWNER.NAME} decided not to execute {PRISONER.NAME} due to conflicting accusations.");
                }
                ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, base.QuestGiver, _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan && _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge != 0);
                ChangeRelationAction.ApplyRelationChangeBetweenHeroes(this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner, this._targetHero, -1 * _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge, this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan && _cfg.values.relationChangeWhenLordRefusedToSupportPeasantRevenge != 0);

                if (base.QuestGiver.HomeSettlement.OwnerClan == Hero.MainHero.Clan &&
                    this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan &&
                 _cfg.values.alwwaysReportPeasantRevengeToClanLeader)
                {
                    //ChangeRelationAction.ApplyRelationChangeBetweenHeroes(party.Owner, executioner, _cfg.values.relationChangeWhenLordRefusedToPayReparations, true);
                    status.Add(event_status.none); // start discuss peasant revenge with party lord who refused to kill criminal
                }
                else
                {
                    //ChangeRelationAction.ApplyRelationChangeBetweenHeroes(party.Owner, executioner, _cfg.values.relationChangeWhenLordRefusedToPayReparations, false);
                }
                status.Add(event_status.party_denied);
            }
        SkipToEnd:

            if (
            status.Contains(event_status.criminal_killed) ||
            status.Contains(event_status.accused_hero_killed) ||
            status.Contains(event_status.criminal_paid) ||
            status.Contains(event_status.clan_paid) ||
            status.Contains(event_status.party_paid))
            {
                base.AddLog(IssueAICompletedTheQuestText);
            }

            #region Log messages

            if (!string.IsNullOrEmpty(message))
            {
                log(message);

                if (!log_message.IsEmpty())
                {
                    if (_cfg.values.showPeasantRevengeLogMessages ||
                       (_cfg.values.showPeasantRevengeLogMessagesForKingdom &&
                        (this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Kingdom == Hero.MainHero.Clan.Kingdom ||
                         this._targetHero.Clan.Kingdom == Hero.MainHero.Clan.Kingdom))
                       )
                    {
                        foreach (string logMessage in log_message)
                        {
                            TaleWorlds.Localization.TextObject textObject = new TaleWorlds.Localization.TextObject(logMessage, null);
                            StringHelpers.SetCharacterProperties("PRISONER", this._targetHero.CharacterObject, textObject, false);
                            if (this._accusedHeroByTargetHero != null)
                            {
                                StringHelpers.SetCharacterProperties("CRIMINALBLAMED", this._accusedHeroByTargetHero.CharacterObject, textObject, false);
                            }
                            StringHelpers.SetCharacterProperties("CRIMINAL", this._targetHero.CharacterObject, textObject, false);
                            StringHelpers.SetCharacterProperties("PARTYOWNER", this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.CharacterObject, textObject, false);
                            StringHelpers.SetCharacterProperties("EXECUTIONER", base.QuestGiver.CharacterObject, textObject, false);
                            StringHelpers.SetCharacterProperties("SETTLEMENTOWNER", base.QuestGiver.HomeSettlement.Owner.CharacterObject, textObject, false);
                            textObject.SetTextVariable("REPARATION", (float)GetReparationValue());

                            if (saver != null)
                            {
                                StringHelpers.SetCharacterProperties("SAVER", saver.CharacterObject, textObject, false);
                            }

                            // InformationManager.DisplayMessage(new InformationMessage(textObject.ToString()));
                            if (this._targetHero.Clan == Hero.MainHero.Clan || this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan == Hero.MainHero.Clan || base.QuestGiver.HomeSettlement.OwnerClan == Hero.MainHero.Clan)
                            {
                                InformationManager.DisplayMessage(new InformationMessage(textObject.ToString(), Color.ConvertStringToColor(_cfg.values.logColorForClan)));
                            }
                            else if (Hero.MainHero.Clan.Kingdom != null &&
                                (this._targetHero.Clan.Kingdom == Hero.MainHero.Clan.Kingdom || this._targetHero.PartyBelongedToAsPrisoner.MobileParty.Owner.Clan.Kingdom == Hero.MainHero.Clan.Kingdom ||
                                base.QuestGiver.HomeSettlement.OwnerClan.Kingdom == Hero.MainHero.Clan.Kingdom))
                            {
                                InformationManager.DisplayMessage(new InformationMessage(textObject.ToString(), Color.ConvertStringToColor(_cfg.values.logColorForKingdom)));
                            }
                            else
                            {
                                InformationManager.DisplayMessage(new InformationMessage(textObject.ToString(), Color.ConvertStringToColor(_cfg.values.logColorForOtherFactions)));
                            }
                        }
                    }
                }
            }
            #endregion

            return status;
        }

        private void _start_conversation(Hero prisoner, Hero other_hero)
        {
            if (prisoner.PartyBelongedToAsPrisoner == null || _revengerParty == null ||
                prisoner.PartyBelongedToAsPrisoner.MobileParty == null) // case, when prisoner is in settlement
                return;

            float peasantRevengePartyTalkToLordDistance = 2f;
            if (prisoner.PartyBelongedToAsPrisoner.Position.Distance(_revengerParty.Position.ToVec2()) < peasantRevengePartyTalkToLordDistance)
            {
                CampaignMapConversation.OpenConversation(
                                    new ConversationCharacterData(prisoner.CharacterObject, null, false, false, false, false, false, false),
                                    new ConversationCharacterData(other_hero.CharacterObject, other_hero.PartyBelongedTo.Party, false, false, false, false, false, false));

            }
        }

        private void RevengerPartyMoveNearTarget(MobileParty mobileParty)
        {
            if (mobileParty != null && _revengerParty != null)
            {
                float peasantRevengePartyWaitLordDistance = 1f;
                Vec2 pposition = mobileParty.Position.ToVec2();
                Vec2 rvec2 = new Vec2(peasantRevengePartyWaitLordDistance >= 0.0f ? peasantRevengePartyWaitLordDistance : 1.0f, 0f);
                rvec2.RotateCCW(MBRandom.RandomFloatRanged(6.28f));
                _revengerParty.SetMoveGoToPoint(new CampaignVec2(rvec2 + pposition, false), MobileParty.NavigationType.Default);
            }
        }



        private MobileParty CreateNotableParty()
        {

            int peasantRevengeMaxPartySize = 20;
            float _ignoreForHours = 6f;
            int size = (int)base.QuestGiver.HomeSettlement.Village.Hearth >= peasantRevengeMaxPartySize - 1 ? peasantRevengeMaxPartySize - 1 : (int)base.QuestGiver.HomeSettlement.Village.Hearth;
            MobileParty mobileParty = MobileParty.CreateParty($"{revengerPartyNameStart}{base.QuestGiver.Name}".Replace(' ', '_'), null);
            CharacterObject villager = base.QuestGiver.CharacterObject.Culture.Villager;
            TroopRoster troopRoster = new TroopRoster(mobileParty.Party);
            TextObject textObject = new TextObject(_cfg.values.revengerPartyName, null);
            troopRoster.AddToCounts(base.QuestGiver.CharacterObject, 1, true, 0, 0, true, -1);
            troopRoster.AddToCounts(villager, size, false, 0, 0, true, -1);
            mobileParty.InitializeMobilePartyAtPosition(troopRoster, new TroopRoster(mobileParty.Party), base.QuestGiver.HomeSettlement.Position);
            mobileParty.InitializePartyTrade(200);
            mobileParty.Party.SetCustomName(textObject);
            mobileParty.SetCustomHomeSettlement(base.QuestGiver.HomeSettlement);
            mobileParty.SetPartyUsedByQuest(true);
            mobileParty.ShouldJoinPlayerBattles = false;
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse"), size);
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("butter"), size);
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("cheese"), size);
            mobileParty.IgnoreForHours(_ignoreForHours);
            mobileParty.Ai.SetDoNotMakeNewDecisions(true);
            mobileParty.Party.SetVisualAsDirty();
            base.AddTrackedObject(mobileParty);
            mobileParty.Party.SetCustomOwner(base.QuestGiver);
            mobileParty.Aggressiveness = 0f;
            return mobileParty;

        }


        //TODO: Fix revenger party, when quest is completed and it i can be attacked (result crash if not fixed).

        private bool RevengerDialogCondition()
        {
            return Hero.OneToOneConversationHero == this._revengerHero;
        }

        private bool NotableDialogCondition()
        {
            return Hero.OneToOneConversationHero == base.QuestGiver;
        }

        private bool RevengerOrQuestGiverDialogCondition()
        {
            return Hero.OneToOneConversationHero == this._revengerHero || Hero.OneToOneConversationHero == base.QuestGiver;
        }

        private bool NotableCancelDialogCondition()
        {
            return (Hero.OneToOneConversationHero == base.QuestGiver &&
            CfgParser.hero_trait_list_condition(base.QuestGiver, _cfg.values.peasantRevengerExcludeTrait, out string parseerror));
        }

        private bool _hero_beleave_the_peasant_is_right_condition(Hero hero, Hero targetRaider, Hero peasant)
        {
            bool peasant_is_right =
            CheckConditions(hero, peasant, _cfg.values.ai.lordTraitsApprovePeasantsPower) ||
            hero.IsFriend(peasant);

            return peasant_is_right;
        }

        private bool CapturerPartyLeaderDialogCondition()
        {
            bool can_party_leader_start_dialogue = (Hero.OneToOneConversationHero != null &&
                    (this._targetHero != null &&
                     this._targetHero.PartyBelongedToAsPrisoner != null &&
                     Hero.OneToOneConversationHero == this._targetHero.PartyBelongedToAsPrisoner.LeaderHero));

            return can_party_leader_start_dialogue;
        }

        private void QuestCanceledConsequences()
        {
            this.CompleteQuestWithCancel();
        }

        private void QuestAcceptedConsequences()
        {
            if (NotableCancelDialogCondition())
            {
                this._startQuestLog = base.AddLog(new TextObject("{=*}But suddenly {QUEST_GIVER.LINK} canceled the issue quest, because of ...", null));
                //base.CompleteQuestWithCancel();
                return;
            }

            base.StartQuest();

            TextObject textObject;
            //TODO: add variations what are dependant on village damage level, notable traits, relations with player, kingdom...
            if (this._targetHero != null)
            {
                if (HeroIsPlayersPrisoner(this._targetHero)) /*PLAYER HAS RAIDER AS PRISONER*/
                {
                    textObject = new TextObject("{=*}You have captured {TARGET_HERO.NAME}, who has been raiding {TARGET_SETTLEMENT} village.", null);
                }
                else
                {
                    if (this._targetHero.CharacterObject.IsPlayerCharacter) /*PLAYER IS THE RAIDER*/
                    {
                        textObject = new TextObject("{=*}{QUEST_GIVER.LINK} said {?QUEST_GIVER.GENDER}she{?}he{\\?} will get revenge on you someday!", null);
                    }
                    else  /*PLAYER DOES NOT HAVE THE RAIDER AS PRISONER*/
                    {
                        textObject = new TextObject("{=*}{QUEST_GIVER.LINK} asked you to capture {TARGET_HERO.NAME}, who has been raiding the {TARGET_SETTLEMENT} village recently.", null);
                    }
                }
            }
            else /*RAIDER IS NOT KNOWN*/
            {
                textObject = new TextObject("{=*}{QUEST_GIVER.LINK} want to give justice to the raiders, who are raiding the {TARGET_SETTLEMENT} village.", null);
            }

            textObject.SetTextVariable("TARGET_SETTLEMENT", this._targetSettlement.Name);
            if (this._targetHero != null)
            {
                StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject, textObject, false);
                if (!this._targetHero.IsHumanPlayerCharacter)
                {
                    base.AddTrackedObject(this._targetHero);
                }
            }
            StringHelpers.SetCharacterProperties("QUEST_GIVER", base.QuestGiver.CharacterObject, textObject, false);
            StringHelpers.SetCharacterProperties("PLAYER", Hero.MainHero.CharacterObject, textObject, false);

            this._startQuestLog = base.AddLog(textObject);

            AddHeroToQuestLog(this._targetHero);


            if (HeroIsPlayersPrisoner(this._targetHero))
                UpdateJournalProgress(this._targetHero, 1);

            //this._checkForMissionEnd=true; //TODO: check if I need to use it.
        }

        private void AddHeroToQuestLog(Hero hero)
        {
            if (hero == null)
                return;

            string text = "{=*}{TARGET_HERO.LINK} of {CLAN}";
            TextObject textObject = new TextObject(text, null);
            StringHelpers.SetCharacterProperties("TARGET_HERO", hero.CharacterObject, textObject, false);
            textObject.SetTextVariable("CLAN", hero.Clan?.EncyclopediaLinkWithName);
            string taskText = "{=*}{NAME}";
            TextObject taskTextObject = new TextObject(taskText, null);
            StringHelpers.SetCharacterProperties("NAME", hero.CharacterObject, taskTextObject, false);

            if (base.JournalEntries.Where((x) => (x.TaskName?.ToString().Equals(taskTextObject.ToString()) ?? false)).Count() == 0)
            {
                this._startQuestLog = base.AddDiscreteLog(textObject, taskTextObject, 0, 1, null, false);
            }
        }

        /// <summary>
        /// Updates hero task status in quest.
        /// </summary>
        /// <param name="hero"></param>
        /// <param name="status"></param>
        /// <returns>true, if status was updated or created</returns>
        private bool UpdateJournalProgress(Hero hero, int status)
        {
            if (hero == this._targetHero)
            {
                UpdateJournalDirectionsProgress(null, hero.Name.ToString(), status);
                return true;
            }
            else if (hero == this._revengerHero)
            {
                if (status == 0)
                {
                    TextObject log_text = StringHelpers.SetCharacterProperties($"HERO", hero.CharacterObject, IssueRevengerIsFreeText);
                    base.AddLog(log_text);
                }
                else
                {
                    TextObject log_text = StringHelpers.SetCharacterProperties($"HERO", hero.CharacterObject, IssueRevengerIsCapturedText);
                    base.AddLog(log_text);
                }

            }
            return false;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="text"></param>
        /// <param name="taskName"></param>
        /// <param name="status"></param>
        private void UpdateJournalDirectionsProgress(string text, string taskName, int status)
        {
            if (base.JournalEntries.Where((x) => (x.TaskName?.ToString().Equals(taskName) ?? false)).Count() == 0 && text != null)
            {
                this._startQuestLog = base.AddDiscreteLog(
                    new TextObject(text),
                    new TextObject(taskName), status, 1, null, false);
            }
            else
            {
                UpdateTaskProgress(taskName, status); // if in case quest already has this direction task, just update 
            }
        }

        private void UpdateTaskProgress(string taskName, int status)
        {
            int journalLogIndex = base.JournalEntries.FindIndex((x) => (x.TaskName != null ? x.TaskName.ToString() == taskName.ToString() : false));
            if (journalLogIndex >= 0 && journalLogIndex < base.JournalEntries.Count)
            {
                base.JournalEntries[journalLogIndex].UpdateCurrentProgress(status);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"Task name: {taskName} was not found and not updated to status {status}.");
            }
        }

        // Conversation with Raider

        protected override void OnFinalize()
        {
            NotCapturedRaiderDialogFlow = null;
            PlayerAccuseHeroPersuasionDialogFlow = null;
            PlayerDiscussRevengerDemandsDialogFlow = null;
            PlayerDiscussNotGuiltyProofDialogFlow = null;
        }

        protected override void SetDialogs()
        {

            /*TODO: revenger party got stuck after player is let free*/
            GetPlayerDiscussRevengerDemandsDialogFlow();
            Campaign.Current.ConversationManager.AddDialogFlow(PlayerDiscussRevengerDemandsDialogFlow, this);
            GetPlayerAccuseHeroPersuasionDialogFlow();
            Campaign.Current.ConversationManager.AddDialogFlow(PlayerAccuseHeroPersuasionDialogFlow, this);
            GetNotCapturedRaiderDialogFlow();
            Campaign.Current.ConversationManager.AddDialogFlow(NotCapturedRaiderDialogFlow, this);
            GetPlayerDiscussNotGuiltyProofDialogFlow();
            Campaign.Current.ConversationManager.AddDialogFlow(PlayerDiscussNotGuiltyProofDialogFlow, this);

            /*todo: need the reward for the quest.*/
            this.OfferDialogFlow = DialogFlow.CreateDialogFlow("issue_classic_quest_start", 100);

            this.OfferDialogFlow.AddDialogLine(
             "issue_classic_quest_start_target_other",
             "issue_classic_quest_start",
             "close_window",
             "{=*}{ISSUE_QUEST_START_QGIVER_OFFER_START}",
             () =>
             {
                 //Target hero is null , if it is player... Should use these lines when player is the raider.
                 TextObject text;
                 if (this._targetHero != null && this._targetHero.IsHumanPlayerCharacter)
                 {
                     text = new TextObject("{=*}You better watch your back!.[if:convo_confused_annoyed]");
                 }
                 else
                 {
                     text = new TextObject("{=*}I'm delighted.[if:convo_delighted][ib:hip]");
                 }

                 MBTextManager.SetTextVariable("ISSUE_QUEST_START_QGIVER_OFFER_START", text);

                 return this.RevengerOrQuestGiverDialogCondition();
             },
              () => { this.QuestAcceptedConsequences(); },
              this, 100, null, null, null);

            this.DiscussDialogFlow = DialogFlow.CreateDialogFlow("quest_discuss", 100);

            this.DiscussDialogFlow.AddDialogLine(
              "quest_discuss_notable_revenge_quest_notable_start_0",
              "quest_discuss",
              "quest_discuss_notable_revenge_quest_pl_options",
              "{=*}How are you dealing with my problem?[if:convo_delighted][ib:hip]",
              () =>
            {
                bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                return this.RevengerOrQuestGiverDialogCondition() && !AICompletedTheQuest;
            },
              null,
              this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
              "quest_discuss_notable_revenge_quest_notable_start_1",
              "quest_discuss",
              "quest_discuss_notable_revenge_quest_pl_options",
              "{=*}The issue is already solved by me.[if:convo_disbelief][ib:hip]",
            () =>
            {
                bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                return this.RevengerOrQuestGiverDialogCondition() && AICompletedTheQuest;
            },
              null,
              this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
                "quest_discuss_notable_revenge_quest_pl_options_0",
                "quest_discuss_notable_revenge_quest_pl_options",
                "close_window",
                "{=*}Well, all right.",
                () =>
                {
                    bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                    return this.RevengerOrQuestGiverDialogCondition() && AICompletedTheQuest;
                },
                () =>
                {
                    CompleteQuestWithCancelConsequences();
                }, this, 100, null, null, null);

            //TODO:add more variations for the notable i.e: if player has no progress for some time, or other events... 
            this.DiscussDialogFlow.AddPlayerLine(
                "quest_discuss_notable_revenge_quest_pl_options_1",
                "quest_discuss_notable_revenge_quest_pl_options",
                "quest_discuss_notable_revenge_quest_re_answer_1",
                "{=*}It is in a progress.",
                () =>
                {
                    bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                    return this.RevengerOrQuestGiverDialogCondition() && !AICompletedTheQuest;
                },
                null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
                "quest_discuss_notable_revenge_quest_pl_options_2",
                "quest_discuss_notable_revenge_quest_pl_options",
                "peasant_revenge_discuss_fate_start",
                "{=*}Let's discuss it.",
                () => { return this.RevengerOrQuestGiverDialogCondition(); },
                null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "quest_discuss_notable_revenge_quest_pl_options_3",
               "quest_discuss_notable_revenge_quest_pl_options",
               "quest_discuss_notable_revenge_quest_re_answer_2",
               "{=*}I need to check something actually.",
               () => { return this.RevengerOrQuestGiverDialogCondition(); },
               null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
             "quest_discuss_notable_revenge_quest_re_answer_1_id",
             "quest_discuss_notable_revenge_quest_re_answer_1",
             "close_window",
             "{=*}That's very good to hear![if:convo_merry]",
            () => { return this.RevengerOrQuestGiverDialogCondition(); },
             null,
             this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
            "quest_discuss_notable_revenge_quest_re_answer_2a_id",
            "quest_discuss_notable_revenge_quest_re_answer_2",
            "close_window",
            "{=*}What's going on?. I already said-I took care of it.[ib:closed2][if:convo_astonished]",
            () =>
            {
                bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                return this.RevengerOrQuestGiverDialogCondition() && AICompletedTheQuest;
            },
            null,
            this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
            "quest_discuss_notable_revenge_quest_re_answer_2_id",
            "quest_discuss_notable_revenge_quest_re_answer_2",
            "close_window",
            "{=*}Came back, when you have something.",
            () =>
            {
                bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));
                return this.RevengerOrQuestGiverDialogCondition() && !AICompletedTheQuest;
            },
            null,
            this, 100, null, null, null);



            PlayerDecideTheFateOfRaidersDialogFlow();
        }


        /// <summary>
        /// discussing the quest with targetHero while hero is not prisoner of player
        /// If hero is not prisoner - with his party:
        /// * 
        /// If hero is prisoner of other AI hero party:
        /// If hero is prisoner in the prison:
        /// When multiple revenge quests target the same hero, only the first active quest owns these dialogue options.
        /// </summary>
        /// <returns></returns>
        private void GetNotCapturedRaiderDialogFlow()
        {
            NotCapturedRaiderDialogFlow = DialogFlow.CreateDialogFlow("hero_main_options", 100);

            NotCapturedRaiderDialogFlow.AddPlayerLine(
               "peasant_revenge_talk_to_captured_start_unknown_targethero",
               "hero_main_options",
               "peasant_revenge_talk_to_captured_hero_reaction_0",
               "{TALK_TO_CAPTURED_RAIDER_START}",
               () =>
               {
                   /*When _targetHero is null , because party got destroyed before quest accepted*/
                   if (this._targetHero == null)
                   {
                       if (Hero.OneToOneConversationHero.LastKnownClosestSettlement != null)
                       {
                           if (Hero.OneToOneConversationHero.LastKnownClosestSettlement.Name.Equals(this.QuestGiver.HomeSettlement.Name))
                           {
                               TextObject text;
                               if (HeroIsPlayersPrisoner(Hero.OneToOneConversationHero))
                               {
                                   text = new TextObject("{=*}Did you recently attacked the village {RAIDEDVILLAGE} .");
                               }
                               else
                               {
                                   text = new TextObject("{=*}What did you do at the village {RAIDEDVILLAGE} recently?");
                               }

                               text = text.SetTextVariable("RAIDEDVILLAGE", this._targetSettlement.Name);
                               MBTextManager.SetTextVariable("TALK_TO_CAPTURED_RAIDER_START", text);
                               return true;
                           }
                           else
                           {
                               log($"NotCapturedRaiderDialogFlow targetHero==null and conversation hero last settlement is not {this.QuestGiver.HomeSettlement.Name}");
                               return false;
                           }
                       }
                       else
                       {
                           log($"NotCapturedRaiderDialogFlow targetHero==null LastKnownClosestSettlement null.");
                           return false;
                       }
                   }
                   else
                   {
                       return false;
                   }
               }, null, this, 120, null, null, null);

            NotCapturedRaiderDialogFlow.AddPlayerLine(
                "peasant_revenge_talk_to_captured_start_known_targethero_other_prisoner",
                "hero_main_options",
                "peasant_revenge_talk_to_captured_hero_reaction_0",
                "{TALK_TO_CAPTURED_RAIDER_START}",
                () =>
                {
                    if (!IsTargetHero(this._targetHero))
                    {
                        return false;
                    }

                    if (this._targetHero != null)
                    {
                        if (Hero.OneToOneConversationHero != this._targetHero)
                        {
                            return false;
                        }
                        else
                        {
                            if (this._targetHero.CharacterObject.IsPlayerCharacter == false &&
                                HeroIsPlayersPrisoner(this._targetHero) == false &&
                                Hero.OneToOneConversationHero == this._targetHero &&
                                this._targetHero.IsPrisoner == true)
                            {
                                TextObject text = new TextObject("{=*}It is time for {QUEST_GIVER.NAME}'s revenge!");/*For identifying the unknown cases*/

                                text.SetCharacterProperties("QUEST_GIVER", QuestGiver.CharacterObject);

                                if (this._targetHero.PartyBelongedTo != null && this._targetHero.PartyBelongedToAsPrisoner == null) /*hero is with party and not prisoner*/
                                {
                                    text = new TextObject("{=*}I have complaints from the village {RAIDEDVILLAGE} you recently attacked.");
                                    text = text.SetTextVariable("RAIDEDVILLAGE", this._targetSettlement.Name);
                                }
                                else if (this._targetHero.PartyBelongedToAsPrisoner != null) /*Target hero is prisoner*/
                                {
                                    text = new TextObject("{=*}You are in big trouble.");
                                }

                                MBTextManager.SetTextVariable("TALK_TO_CAPTURED_RAIDER_START", text);
                                return true;
                            }
                            else
                            {
                                return false;
                            }
                        }
                    }
                    else
                    {
                        return false;
                    }
                }, null, this, 120, null, null, null);

            NotCapturedRaiderDialogFlow.AddPlayerLine(
            "peasant_revenge_talk_to_captured_start_known_targethero_players_prisoner",
            "hero_main_options",
            "peasant_revenge_talk_to_captured_hero_reaction_0",
            "{TALK_TO_CAPTURED_RAIDER_START}",
            () =>
            {
                if (!IsTargetHero(this._targetHero))
                {
                    return false;
                }

                if (this._targetHero != null)
                {
                    if (Hero.OneToOneConversationHero != this._targetHero)
                    {
                        return false;
                    }
                    else
                    {
                        if (this._targetHero.CharacterObject.IsPlayerCharacter == false &&
                            HeroIsPlayersPrisoner(this._targetHero) == true &&
                            Hero.OneToOneConversationHero == this._targetHero)
                        {
                            TextObject text = new TextObject("{=*}It is time for {QUEST_GIVER.NAME}'s revenge!");/*For identifying the unknown cases*/

                            text.SetCharacterProperties("QUEST_GIVER", QuestGiver.CharacterObject);

                            if (this._targetHero.PartyBelongedTo != null && this._targetHero.PartyBelongedToAsPrisoner == null) /*hero is with party and not prisoner*/
                            {
                                text = new TextObject("{=*}I have complaints from the village {RAIDEDVILLAGE} you recently attacked.");
                                text = text.SetTextVariable("RAIDEDVILLAGE", this._targetSettlement.Name);
                            }
                            else if (this._targetHero.PartyBelongedToAsPrisoner != null) /*Target hero is prisoner*/
                            {
                                text = new TextObject("{=*}You are in big trouble.");
                            }
                            log($"Setting 2 {this._targetSettlement.Name}");
                            MBTextManager.SetTextVariable("TALK_TO_CAPTURED_RAIDER_START", text);
                            return true;
                        }
                        else
                        {
                            return false;
                        }
                    }
                }
                else
                {
                    return false;
                }
            }, null, this, 120, null, null, null);

            NotCapturedRaiderDialogFlow.AddPlayerLine(
            "peasant_revenge_talk_to_captured_start_known_targethero_not_prisoner",
            "hero_main_options",
            "peasant_revenge_talk_to_captured_hero_reaction_0",
            "{TALK_TO_CAPTURED_RAIDER_START}",
            () =>
            {
                if (!IsTargetHero(this._targetHero))
                {
                    return false;
                }

                if (this._targetHero != null)
                {
                    if (Hero.OneToOneConversationHero != this._targetHero)
                    {
                        return false;
                    }
                    else
                    {
                        if (this._targetHero.CharacterObject.IsPlayerCharacter == false &&
                            this._targetHero.IsPrisoner == false &&
                            Hero.OneToOneConversationHero == this._targetHero)
                        {
                            TextObject text = new TextObject("{=*}It is time for {QUEST_GIVER.NAME}'s revenge!");/*For identifying the unknown cases*/

                            text.SetCharacterProperties("QUEST_GIVER", QuestGiver.CharacterObject);

                            if (this._targetHero.PartyBelongedTo != null && this._targetHero.PartyBelongedToAsPrisoner == null) /*hero is with party and not prisoner*/
                            {
                                text = new TextObject("{=*}" + $"I have complaints from the village {this._targetSettlement.Name} you recently attacked.");
                            }
                            else if (this._targetHero.PartyBelongedToAsPrisoner != null) /*Target hero is prisoner*/
                            {
                                text = new TextObject("{=*}You are in big trouble.");
                            }
                            log($"Setting 3 {this._targetSettlement.Name}");
                            MBTextManager.SetTextVariable("TALK_TO_CAPTURED_RAIDER_START", text);
                            return true;
                        }
                        else
                        {
                            return false;
                        }
                    }
                }
                else
                {
                    return false;
                }
            }, null, this, 120, null, null, null);

            NotCapturedRaiderDialogFlow.AddDialogLine(
              "peasant_revenge_talk_to_captured_hero_reaction_0_id",
              "peasant_revenge_talk_to_captured_hero_reaction_0",
              "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
              "{=*}What do we need to discuss here?[if:convo_shocked]",
              () => { return IsTargetHero(this._targetHero); },
              null,
              this, 100, null, null, null);

            NotCapturedRaiderDialogFlow.AddDialogLine(
            "peasant_revenge_talk_to_captured_hero_reaction_1_id",
            "peasant_revenge_talk_to_captured_hero_reaction_0",
            "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
            "{=*}So what?[if:convo_mocking_revenge]",
            () => { return (this._targetHero == null && HeroIsPlayersPrisoner(Hero.OneToOneConversationHero)); },
            null,
            this, 100, null, null, null);

            NotCapturedRaiderDialogFlow.AddDialogLine(
            "peasant_revenge_talk_to_captured_hero_reaction_2_id",
            "peasant_revenge_talk_to_captured_hero_reaction_0",
            "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
            "{=*}Teached peasants how to be a good peasants.[if:convo_mocking_teasing]",
            () => { return (this._targetHero == null && !HeroIsPlayersPrisoner(Hero.OneToOneConversationHero)); },
            null,
            this, 100, null, null, null);

            NotCapturedRaiderDialogFlow.AddDialogLine(
            "peasant_revenge_talk_to_captured_hero_reaction_3_id",
            "peasant_revenge_talk_to_captured_hero_reaction_0",
            "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
            "{=*}Cha! Why does it matter?[if:convo_mocking_teasing]",
            () => { return this._targetHero != null && this._targetHero.IsPrisoner == false && IsTargetHero(this._targetHero); },
            null,
            this, 100, null, null, null);

            /*TODO: Talk with target hero how hero could pay reparation...*/
            NotCapturedRaiderDialogFlow.AddPlayerLine(
               "peasant_revenge_talk_to_captured_hero_reaction_pl_options_0",
               "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
               "close_window",
               "{=*}Nothing important...",
               () => { return IsTargetHero(this._targetHero); },
               () => { leave_encounter_and_mission(); }, this, 100, (out TextObject hintText) =>
               {
                   hintText = new TextObject("{=*} Leave conversation.");
                   return true;
               }, null, null);
            /*TODO: change to persuasion*/
            NotCapturedRaiderDialogFlow.AddPlayerLine(
                  "peasant_revenge_talk_to_captured_hero_reaction_pl_options_1",
                  "peasant_revenge_talk_to_captured_hero_reaction_pl_options",
                  "peasant_revenge_talk_to_captured_hero_answer_options",
                  "{=*}It is very serious mater.",
                  () => { return IsTargetHero(this._targetHero); },
                  () => { /*TODO: should change player's trait exp on used option here.*/ },
                  this, 100, (out TextObject hintText) =>
                  {
                      hintText = new TextObject("{=*} +Calculating");
                      return true;
                  }, null, null);

            /*TODO: make answer dependant on persuation - traits, relations, status*/
            /*WHEN IN THE CASTLE*/
            NotCapturedRaiderDialogFlow.AddDialogLine(
             "peasant_revenge_talk_to_captured_hero_answer_options_in_settlement",
             "peasant_revenge_talk_to_captured_hero_answer_options",
             "hero_main_options",
             "{=*}The peasants can bang their heads into castle walls now! I'm untouchable to their filthy hands![if:convo_huge_smile]",
              () =>
              {
                  bool in_the_castle = (this._targetHero.CurrentSettlement != null &&
                                            this._targetHero.CurrentSettlement.IsCastle);

                  return in_the_castle && IsTargetHero(this._targetHero);
              },
             null,
             this, 100, null, null, null);


            NotCapturedRaiderDialogFlow.AddDialogLine(
             "peasant_revenge_talk_to_captured_hero_answer_options_agree_0",
             "peasant_revenge_talk_to_captured_hero_answer_options",
             "hero_main_options",
             "{=*}I agree, my peasants must be happy [if:convo_thinking]",
              () =>
              {
                  bool same_settlement_clan = this._targetHero.Clan == this._targetSettlement.OwnerClan;
                  return same_settlement_clan && IsTargetHero(this._targetHero);
              },
             null,
             this, 100, null, null, null);

            NotCapturedRaiderDialogFlow.AddDialogLine(
            "peasant_revenge_talk_to_captured_hero_answer_options_disagree_1",
            "peasant_revenge_talk_to_captured_hero_answer_options",
            "hero_main_options",
            "{=*}This peasant is not my subject, so I do not care.[if:convo_angry]",
             () =>
             {
                 bool same_settlement_clan = this._targetHero.Clan == this._targetSettlement.OwnerClan;
                 return !same_settlement_clan && IsTargetHero(this._targetHero);
             },
            null,
            this, 100, null, null, null);



        }

        /// <summary>
        /// discussing the quest progress with the raider or quest giver
        /// - Let kill the raider (player or AI)
        ///     - When player is the raider
        ///         - Player let to be executed.         
        ///     - When other AI is the raider
        ///         - The raider is killed.
        ///         - When no AI has been found as target hero
        ///             - Player let to be executed.
        /// * Persuade to continue the revenge against the criminal's clan, when the target hero died , but not by revenger's influence.
        /// - Execute the companion as resposible for not defending the village
        ///     - Player let companion to be executed. TODO: Need persuation
        /// - Accusation:   TODO: Notable must be persueded to do execution of the accused hero.
        ///     - If accusation success:
        ///         - kill accused 0
        ///         - kill accused 1
        ///         - kill accused 2
        ///         - kill accused 3     
        ///     - If accusation fail, but have prisoners:
        ///         - kill prisoner 0
        ///     - Return to previous meniu - say that dont know who is raider yet
        /// - Pay (raider (player or AI))
        /// - Pay (in place of raider (AI)) // TODO: Need persuation
        /// - Ask to drop revenge
        ///     - Player chop the raider
        ///     - Companion chop the raider
        ///     * Persuade the questGiver or revenger to drop the revenge  // TODO: Need persuation (actually has persuasion now in top dialog.)
        /// - Abandon the quest
        /// - Return to previous meniu
        /// </summary>
        /// TODO: fix ,When target hero died raider is stuck.
        ///         Maybe add dialogue for peasant i.e.: "Batard died before I could!... Maybe someone else should die/pay because of it."
        /// TODO: fix the crash when encountered quest pary which is now enemy and map event is deciding
        /// TODO: if criminal is the king of the peasant dialogue maybe should be different.
        ///  if party should join battle.
        /// <returns></returns>
        private void PlayerDecideTheFateOfRaidersDialogFlow()
        {
            this.DiscussDialogFlow.AddPlayerLine(
                "quest_discuss_notable_revenge_revenger_start",
                "hero_main_options",
                "peasant_revenge_discuss_fate_start",
                "{=*}Let's discuss your revenge.",
                () => { return this.RevengerDialogCondition(); },
                null, this, 120, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
               "peasant_revenge_discuss_fate_start_id",
               "peasant_revenge_discuss_fate_start",
               "peasant_revenge_discuss_fate_pl_options",
               "{=*}What do we need to discuss here?[if:convo_shocked]",
                () =>
                {
                    return this.RevengerOrQuestGiverDialogCondition() && _targetHero.IsAlive == true;
                }, null,
               this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
               "peasant_revenge_discuss_fate_start_id_2",
               "peasant_revenge_discuss_fate_start",
               "peasant_revenge_discuss_fate_pl_options",
               "{=*}The criminal managed to die early. Who will pay me now?[if:convo_confused_annoyed]",
                () =>
                {
                    return this.RevengerOrQuestGiverDialogCondition() && _targetHero.IsAlive == false;
                }, null,
               this, 100, null, null, null);
            //TODO: player should offer to choose different victim of the revenge (criminal's clan members...) - persuation

            /*RAIDER DIE*/
            this.DiscussDialogFlow.AddPlayerLine(
                "peasant_revenge_discuss_fate_pl_options_raider_kill",
                "peasant_revenge_discuss_fate_pl_options",
                "peasant_revenge_discuss_fate_raider_killed_success",
                "{DISCUSS_LET_KILL_RAIDER}",
                () =>
                {
                    if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                        return false;

                    if (_targetHero == null)
                    {
                        TextObject text = new TextObject("{=*}I do not know who are the raiders. I failed you. I should be beheaded."); //All I can do is to let you kill whoever you find guilty.
                        MBTextManager.SetTextVariable("DISCUSS_LET_KILL_RAIDER", text);
                        return true;

                    }
                    else if (this._targetHero == Hero.MainHero)
                    {
                        TextObject text = new TextObject("{=*}You can have my head.");
                        MBTextManager.SetTextVariable("DISCUSS_LET_KILL_RAIDER", text);
                        return true;
                    }
                    else
                    {
                        TextObject text = new TextObject("{=*}{TARGET_HERO.NAME} should die.");
                        StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject, text, false);
                        MBTextManager.SetTextVariable("DISCUSS_LET_KILL_RAIDER", text);
                        return HeroIsPlayersPrisoner(this._targetHero);
                    }
                },
                () =>
                {

                }, this, 100, null, null, null);
            /*RAIDER PAY*/
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_raider_pay",
               "peasant_revenge_discuss_fate_pl_options",
               "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_received_pay",
               "{DISCUSS_LET_PAY_RAIDER}",
               () =>
               {
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;

                   if (_targetHero == null)
                   {
                       return false;
                   }
                   else if (_targetHero == Hero.MainHero)
                   {
                       TextObject text = new TextObject("{=*}I'll pay {REPARATION}{GOLD_ICON}.");
                       MBTextManager.SetTextVariable("REPARATION", _get_reparation_value(), text);
                       MBTextManager.SetTextVariable("DISCUSS_LET_PAY_RAIDER", text);
                       return true;
                   }
                   else
                   {
                       TextObject text = new TextObject("{=*}{TARGET_HERO.NAME} will pay {REPARATION}{GOLD_ICON}.");
                       StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject, text, false);
                       MBTextManager.SetTextVariable("REPARATION", _get_reparation_value(), text);
                       MBTextManager.SetTextVariable("DISCUSS_LET_PAY_RAIDER", text);
                       return HeroIsPlayersPrisoner(this._targetHero);
                   }

               }, null, this, 100, null, null, null);
            /*PAY IN PLACE OF AI*/
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_in_raiders_place_pay",
               "peasant_revenge_discuss_fate_pl_options",
               "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_receiving_pay",
               "{DISCUSS_PAY_IN_RAIDER}",
               () =>
               {
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;

                   if (_targetHero != null && _targetHero != Hero.MainHero /*&& !HeroIsPlayersPrisoner(this._targetHero)*/)
                   {
                       TextObject text = new TextObject("{=*}I'll pay {REPARATION}{GOLD_ICON} in place of {TARGET_HERO.NAME}.");
                       StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject, text, false);
                       MBTextManager.SetTextVariable("REPARATION", _get_reparation_value(), text);
                       MBTextManager.SetTextVariable("DISCUSS_PAY_IN_RAIDER", text);

                       return true;
                   }
                   else if (_targetHero == null)
                   {
                       TextObject text = new TextObject("{=*}I'll pay {REPARATION}{GOLD_ICON} in place of the raider.");
                       MBTextManager.SetTextVariable("REPARATION", _get_reparation_value(), text);
                       MBTextManager.SetTextVariable("DISCUSS_PAY_IN_RAIDER", text);
                       return true;

                   }
                   else
                   {
                       return false;
                   }

               }, null, this, 100, null, null, null);
            /*BLAME*/
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_blame",
               "peasant_revenge_discuss_fate_pl_options",
               "peasant_revenge_discuss_fate_pl_blame",
               "{=*}But {TARGET_HERO.NAME} may be not the criminal...",
               () =>
               {
                   if (_targetHero == null)
                       return false;

                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject);
                   return true;
               },
               null, this, 100, (out TextObject hintText) =>
               {
                   hintText = new TextObject("{=*} Blame other hero for the crime.");
                   return true;
               }, null, null);

            this.DiscussDialogFlow.AddDialogLine(
               "peasant_revenge_discuss_fate_pl_blame_id",
               "peasant_revenge_discuss_fate_pl_blame",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "{=*}Who is then?[if:convo_furious]", () =>
               {
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   return true;
               },
               null,
               this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_blame_options_0",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "close_window",
               "{=*}{accuseD0.NAME}",
               () =>
               {
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   return _hero_can_accuse_condition(this._targetHero, 0);
               },
               () =>
               {

                   Hero hero_accused = get_prisoner_blamed(this._targetHero, 0);
                   TextObject text = new TextObject("{=*}You blamed {accuseD0.LINK} for the crime.");
                   StringHelpers.SetCharacterProperties($"accuseD{0}", hero_accused.CharacterObject, text);
                   base.AddLog(text);
                   if (HeroIsPlayersPrisoner(hero_accused))
                   {
                       ExecuteHero(this.QuestGiver, hero_accused);
                       base.AddLog(IssueSuccessText);
                   }
                   leave_encounter_and_mission();
               },
               this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_blame_options_1",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "close_window",
               "{=*}{accuseD1.NAME}",
               () =>
               {
                   if (_targetHero == null)
                       return false;
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   return _hero_can_accuse_condition(this._targetHero, 1);
               },
               () =>
               {
                   Hero hero_accused = get_prisoner_blamed(this._targetHero, 1);
                   TextObject text = new TextObject("{=*}You blamed {accuseD1.LINK} for the crime.");
                   StringHelpers.SetCharacterProperties($"accuseD{1}", hero_accused.CharacterObject, text);
                   base.AddLog(text);
                   if (HeroIsPlayersPrisoner(hero_accused))
                   {
                       ExecuteHero(this.QuestGiver, hero_accused);
                       base.AddLog(IssueSuccessText);
                   }
                   leave_encounter_and_mission();
               },
               this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_blame_options_2",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "close_window",
               "{=*}{accuseD2.NAME}",
               () =>
               {
                   if (_targetHero == null)
                       return false;
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   return _hero_can_accuse_condition(this._targetHero, 2);
               },
               () =>
               {
                   Hero hero_accused = get_prisoner_blamed(this._targetHero, 2);
                   TextObject text = new TextObject("{=*}You blamed {accuseD2.LINK} for the crime.");
                   StringHelpers.SetCharacterProperties($"accuseD{2}", hero_accused.CharacterObject, text);
                   base.AddLog(text);
                   if (HeroIsPlayersPrisoner(hero_accused))
                   {
                       ExecuteHero(this.QuestGiver, hero_accused);
                       base.AddLog(IssueSuccessText);
                   }
                   leave_encounter_and_mission();
               },
               this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_blame_options_3",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "close_window",
               "{=*}{accuseD3.NAME}",
               () =>
               {
                   if (_targetHero == null)
                       return false;
                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   return _hero_can_accuse_condition(this._targetHero, 3);
               },
               () =>
               {
                   Hero hero_accused = get_prisoner_blamed(this._targetHero, 3);
                   TextObject text = new TextObject("{=*}You blamed {accuseD3.LINK} for the crime.");
                   StringHelpers.SetCharacterProperties($"accuseD{3}", hero_accused.CharacterObject, text);
                   base.AddLog(text);
                   if (HeroIsPlayersPrisoner(hero_accused))
                   {
                       ExecuteHero(this.QuestGiver, hero_accused);
                       base.AddLog(IssueSuccessText);
                   }
                   leave_encounter_and_mission();
               },
               this, 100, null, null);
            /*When method get_prisoner_blamed fails to get the prisoner , we can blame any other prisoner in the target hero party prisoner roster*/
            this.DiscussDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_fate_pl_blame_options_4",
              "peasant_revenge_discuss_fate_pl_blame_options",
              "close_window",
              "{=*}{accuseD0.NAME}",
              () =>
              {
                  if (_targetHero == null)
                      return false;
                  if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                      return false;
                  return _hero_can_accuse_prisoner_condition(Hero.MainHero, this._targetHero, 0) &&
                  !_hero_can_accuse_condition(this._targetHero, 0);
              },
              () =>
              {
                  Hero hero_accused = get_any_prisoner_to_be_blamed(Hero.MainHero, this._targetHero, 0);
                  TextObject text = new TextObject("{=*}You blamed {accuseD0.LINK} for the crime.");
                  StringHelpers.SetCharacterProperties($"accuseD{0}", hero_accused.CharacterObject, text);
                  base.AddLog(text);
                  ExecuteHero(this.QuestGiver, hero_accused);
                  base.AddLog(IssueSuccessText);
                  leave_encounter_and_mission();
              },
              this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_blame_options_n",
               "peasant_revenge_discuss_fate_pl_blame_options",
               "quest_discuss",
               "{=*}I will find out soon.", () =>
               {
                   if (!IsQuestGiverHero(this.QuestGiver))
                       return false;
                   return true;
               }, null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
           "peasant_revenge_discuss_fate_pl_blame_options_nr",
           "peasant_revenge_discuss_fate_pl_blame_options",
           "peasant_revenge_discuss_fate_start",
           "{=*}I will find out soon.", () =>
           {
               if (!RevengerDialogCondition())
                   return false;
               return true;
           }, null, this, 100, null, null, null);

            /*BLAME COMPANION*/

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_blame_companion",
               "peasant_revenge_discuss_fate_pl_options",
               "peasant_revenge_discuss_fate_pl_blame_companion",
               "{=*}Shame on my clan for failing to defend your village. Let me punish those responsible for this.",
               () =>
               {
                   if (_targetHero == null)
                       return false;

                   if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                       return false;
                   StringHelpers.SetCharacterProperties("TARGET_HERO", this._targetHero.CharacterObject);
                   return true;
               },
               null, this, 100, (out TextObject hintText) =>
               {

                   hintText = new TextObject("{=*} Blame your clan member.");
                   return true;
               }, null, null);

            this.DiscussDialogFlow.AddDialogLine(
            "peasant_revenge_discuss_fate_pl_blame_companion_who",
            "peasant_revenge_discuss_fate_pl_blame_companion",
            "peasant_revenge_discuss_fate_pl_blame_companion_options",
            "{=*}Who is then?[if:convo_furious]", () =>
            {
                if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                    return false;
                return true;
            },
            null,
            this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
            "peasant_revenge_discuss_fate_pl_blame_companion_options_0",
            "peasant_revenge_discuss_fate_pl_blame_companion_options",
            "close_window",
            "{=*}{accusedC0.NAME}",
            () =>
            {
                if (_targetHero == null)
                    return false;
                if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                    return false;

                Hero hero_accused = get_companion_blamed(Hero.MainHero, 0);

                if (hero_accused != null)
                {
                    log("No hero to accuse.");
                    StringHelpers.SetCharacterProperties($"accusedC{0}", hero_accused.CharacterObject);
                    return true;
                }
                else
                {
                    return false;
                }
            },
            () =>
            {
                Hero hero_accused = get_companion_blamed(Hero.MainHero, 0);
                TextObject text = new TextObject("{=*}You blamed {accusedC0.LINK} for the failure to defend the peasants.");
                StringHelpers.SetCharacterProperties($"accusedC{0}", hero_accused.CharacterObject, text);
                base.AddLog(text);
                if (IsQuestGiverHero(this.QuestGiver))
                {
                    ExecuteHero(this.QuestGiver, hero_accused);
                }
                else if (RevengerDialogCondition())
                {
                    ExecuteHero(this._revengerHero, hero_accused);
                }
                base.AddLog(IssueSuccessText);
                leave_encounter_and_mission();
            },
            this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
                    "peasant_revenge_discuss_fate_pl_blame_companion_options_nr",
                    "peasant_revenge_discuss_fate_pl_blame_companion_options",
                    "peasant_revenge_discuss_fate_start",
                    "{=*}I will find out soon.", () =>
                    {
                        if (!RevengerDialogCondition())
                            return false;
                        return true;
                    }, null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_fate_pl_blame_companion_options_n",
              "peasant_revenge_discuss_fate_pl_blame_companion_options",
              "quest_discuss",
              "{=*}I will find out soon.", () =>
              {
                  if (!IsQuestGiverHero(this.QuestGiver))
                      return false;
                  return true;
              }, null, this, 100, null, null, null);

            /*DROP REVENGE
            TODO: if player met the party and demand the drop revenge while player's party is lower strength, peasand should attack.
            */
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_drop",
               "peasant_revenge_discuss_fate_pl_options",
               "peasant_revenge_discuss_fate_stop_or_else",
               "{=*}You should drop your revenge, or else...", () => { return (IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()); }, null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
             "peasant_revenge_any_revenger_or_else",
             "peasant_revenge_discuss_fate_stop_or_else",
             "peasant_revenge_discuss_fate_stop_or_else_options",
             "{=*}What else?[rf:idle_angry][ib:closed][if:idle_angry]", () => { return (IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()); }, null, this, 200, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_fate_stop_or_else_options_0",
             "peasant_revenge_discuss_fate_stop_or_else_options",
             "close_window",
             "{=*}I will chop your head off!",
             () => { return (IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()); },
             () =>
             {

                 leave_encounter_and_mission();
                 TextObject text = new TextObject("{=*}You beheaded the {VICTIM.LINK}.");
                 if (IsQuestGiverHero(this.QuestGiver))
                 {
                     StringHelpers.SetCharacterProperties($"VICTIM", QuestGiver.CharacterObject, text);
                     ExecuteHero(Hero.MainHero, this.QuestGiver);
                 }
                 else if (RevengerDialogCondition())
                 {
                     StringHelpers.SetCharacterProperties($"VICTIM", _revengerHero.CharacterObject, text);
                     ExecuteHero(Hero.MainHero, this._revengerHero);
                 }

                 base.AddLog(text);
                 base.AddLog(IssueSuccessText);
             },
             this, 100, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_fate_stop_or_else_options_1",
              "peasant_revenge_discuss_fate_stop_or_else_options",
               "close_window",
              "{=*}{EXECUTIONER.LINK} will chop your head off!",
              () =>
              {
                  if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition())) return false;
                  return peasant_revenge_get_executioner_companion_condition();
              },
              () =>
              {
                  TextObject text = new TextObject("{=*}{EXECUTIONER.LINK} beheaded the {VICTIM.LINK}.");
                  leave_encounter_and_mission();
                  if (IsQuestGiverHero(this.QuestGiver))
                  {
                      StringHelpers.SetCharacterProperties($"VICTIM", QuestGiver.CharacterObject, text);
                      ExecuteHero(get_first_companion(), this.QuestGiver);
                  }
                  else if (RevengerDialogCondition())
                  {
                      StringHelpers.SetCharacterProperties($"VICTIM", _revengerHero.CharacterObject, text);
                      ExecuteHero(get_first_companion(), this._revengerHero);
                  }

                  base.AddLog(text);
                  base.AddLog(IssueSuccessText);
              }, this, 100, null, null);

#if PERSUADE_THE_PEASANT_TO_DROP_REVENGE

                this.DiscussDialogFlow.AddPlayerLine(
                  "peasant_revenge_discuss_fate_stop_or_else_options_2",
                  "peasant_revenge_discuss_fate_stop_or_else_options",
                  "peasant_revenge_discuss_fate_stop_or_else_options_2_start_persuasion",
                  "{PAYER_COMMENT_REVENGE_TEACH}",
                  new ConversationSentence.OnConditionDelegate(peasant_revenge_player_not_happy_with_peasant_teach_condition),
                  new ConversationSentence.OnConsequenceDelegate(peasant_revenge_player_not_happy_with_peasant_teach_consequence),
                  125,
                  new ConversationSentence.OnClickableConditionDelegate(this.peasant_revenge_player_not_happy_with_peasant_start_teach_clickable));
#endif
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_stop_or_else_options_n",
               "peasant_revenge_discuss_fate_stop_or_else_options",
               "quest_discuss",
               "{=*}Nevermind.", () => { return (IsQuestGiverHero(this.QuestGiver)); }, null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_stop_or_else_options_nr",
               "peasant_revenge_discuss_fate_stop_or_else_options",
               "hero_main_options",
               "{=*}Nevermind.", () => { return (RevengerDialogCondition()); }, null, this, 100, null, null, null);


            /*PAYING INSTEAD OF CRIMINAL*/
            this.DiscussDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_receiving_pay_success",
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_receiving_pay",
             "close_window",
             "{=*}{PL_PAY_INSTEAD_OF_CR_ACC}",
             () =>
             {
                 if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                     return false;
                 if (this._targetHero == null)
                     return true;
                 return hero_would_accept_reparation_from_others_instead_of_criminal(this.QuestGiver, this._targetHero);
             },
             () =>
             {
                 if (this._targetHero != null)
                 {
                     if (Hero.MainHero == this._targetHero)
                     {
                         _pay_reparation(Hero.MainHero, base.QuestGiver);
                     }
                     else
                     {
                         _pay_reparation(this._targetHero, base.QuestGiver);
                     }
                 }
                 else
                 {
                     _pay_reparation(Hero.MainHero, base.QuestGiver);
                 }
                 base.AddLog(IssueSuccessText);
             }, this, 100, null, null, null);

            this.DiscussDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_receiving_pay_fail",
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_receiving_pay",
             "peasant_revenge_discuss_fate_pl_options",
             "{=*}{PL_PAY_INSTEAD_OF_CR}",
             () =>
             {
                 if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                     return false;
                 if (this._targetHero == null)
                     return false;
                 return !hero_would_accept_reparation_from_others_instead_of_criminal(this.QuestGiver, this._targetHero);
             },
             () =>
             {
                 /* _pay_reparation(this._targetHero,base.QuestGiver);
                  base.AddLog(IssueSuccessText);*/
             }, this, 100, null, null, null);

            /*CANCEL QUEST*/
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_abandon",
               "peasant_revenge_discuss_fate_pl_options",
               "close_window",
               "{=*}I do not care about your revenge.", () => { return RevengerDialogCondition() || IsQuestGiverHero(this.QuestGiver); }, () =>
               {
                   leave_encounter_and_mission();
                   base.AddLog(IssueCancelText);
               }, this, 100, (out TextObject hintText) =>
               {
                   hintText = new TextObject("{=*} Cancel the quest.");
                   return true;
               }, null, null);
            /*GO BACK*/
            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_n",
               "peasant_revenge_discuss_fate_pl_options",
               "quest_discuss",
               "{=*}Nevermind.", () => { if (!(IsQuestGiverHero(this.QuestGiver))) return false; return true; }, null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_fate_pl_options_nr",
               "peasant_revenge_discuss_fate_pl_options",
               "close_window",
               "{=*}Nevermind.", () => { if (!(RevengerDialogCondition())) return false; return true; }, null, this, 100, null, null, null);


            /*SUCCESS*/
            this.DiscussDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_received_pay_success",
             "peasant_revenge_discuss_fate_pl_options_raider_pay_peasant_received_pay",
             "close_window",
             "{=PRev0037}I'm pleased.[if:convo_happy]",
             () =>
             {
                 if (!(IsQuestGiverHero(this.QuestGiver) || RevengerDialogCondition()))
                     return false;
                 if (this._targetHero == null)
                     return false;
                 return RevengerDialogCondition() || IsQuestGiverHero(this.QuestGiver); //hero_would_accept_reparation_from_criminal(this.QuestGiver, this._targetHero);
             },
             () =>
             {
                 _pay_reparation(this._targetHero, base.QuestGiver);
                 base.AddLog(IssueSuccessText);
                 leave_encounter_and_mission();
             }, this, 100, null, null, null);

            /*THE END 1*/


            this.DiscussDialogFlow.AddDialogLine(
           "peasant_revenge_discuss_fate_raider_killed_success_1",
           "peasant_revenge_discuss_fate_raider_killed_success",
           "peasant_revenge_discuss_fate_raider_killed_success_pl_option",
           "{=*}Revenge!.[if:convo_mocking_revenge]",
           () =>
           {
               return RevengerDialogCondition() || IsQuestGiverHero(this.QuestGiver);
           },
          null, this, 100, null, null, null);

            this.DiscussDialogFlow.AddPlayerLine(
            "peasant_revenge_discuss_fate_raider_killed_success_1_pl_options_0",
            "peasant_revenge_discuss_fate_raider_killed_success_pl_option",
            "close_window",
            "{=*}...", () => { return RevengerDialogCondition() || IsQuestGiverHero(this.QuestGiver); }, () =>
            {
                leave_encounter_and_mission();

                if (_targetHero == null)
                {
                    base.AddLog(IssueFailText);
                    if (RevengerDialogCondition())
                    {
                        ExecuteHero(_revengerHero, Hero.MainHero);
                    }
                    else if (IsQuestGiverHero(this.QuestGiver))
                    {
                        ExecuteHero(base.QuestGiver, Hero.MainHero);
                    }
                }
                else
                {
                    if (this._targetHero == Hero.MainHero)
                    {
                        base.AddLog(IssueFailText);
                    }
                    else
                    {
                        base.AddLog(IssueSuccessText);
                    }

                    if (RevengerDialogCondition())
                    {
                        ExecuteHero(_revengerHero, this._targetHero);
                    }
                    else if (IsQuestGiverHero(this.QuestGiver))
                    {
                        ExecuteHero(base.QuestGiver, this._targetHero);
                    }
                }
            }
             , this, 100, null, null, null);
        }



        /// <summary>
        /// When player is captured by other AI, and hero start dialogue, because raider party arrive to execute the revenge.
        /// Initial options:          
        /// - Pay
        /// - Not Pay (AI hero may let player live)
        /// - Other AI pays the reparation  // TODO: Need persuation. TODO: Fix Dialog is set inccorrectly.
        /// * Blame other AI prisoner (persuade the AI hero?)                        TODO: persuade the lord "player is not the criminal"
        ///     * Mobile party hero who captured the criminal is checking if the acussation is valid one.The mobile party hero will:
        ///         * Agree with acussation without questions asked (has traits and relations, and situation of clans involved agree)
        ///         Persuation options otherwise:
        ///         * Target hero blame accused hero traits.
        ///         * Target hero blame accused hero relations with raided village clan.
        ///         * Target hero blame accused hero relations with raided notable.
        ///         * Target hero blame the clan/kingdom decision.
        ///         * Try sound convincing.
        ///     * If there is no valid acussation hero, then player will try to proof the innocence. //TODO: Finish persuasion options.
        ///         - Party leader does not believe the player, and move to initial dialog options.
        ///         - Party leader ask for proof of player's innocense.
        ///             - Player confirms that he has proof.
        ///                 * Persuade the party leader.
        ///                     * The party leader refuse persuasion, if the status has proof failed state.
        ///                     * The party leader is persuaded - player do not need to pay or be executed.
        ///                     * The party leader is not persuaded - player need to pay or be executed.
        ///             - Player says he does not have proof.
        ///                 - Party leader denies the revenge anyway without proof.
        ///                 - Party leader do not allow the player to leave without proof. Returning to initial dialog options.
        /// 
        ///         
        /// * Cannot accept to kill because blamed or criminal due to conflict.      TODO: all  // TODO: Need persuation
        /// * Return to previous meniu (after not confirmed blame, not succesfull barter)
        /// </summary>
        /// <returns></returns>
        private void GetPlayerDiscussRevengerDemandsDialogFlow()
        {
            PlayerDiscussRevengerDemandsDialogFlow = DialogFlow.CreateDialogFlow("start", 500).
                    NpcLine(new TextObject("{=PRev0001}You looted nearby village. Peasants demand to cut someone's head off. What will you say?[rf:idle_angry][ib:closed][if:idle_angry]", null), null, null).
                    Condition(() =>
                    {
                        bool player_is_target_and_prisoner = this.CapturerPartyLeaderDialogCondition() && PlayerIsHeroPrisoner(Hero.OneToOneConversationHero);
                        return player_is_target_and_prisoner;
                    }).GotoDialogState("peasant_revenge_discuss_pr_demands_pl_options");

            /*PAY*/
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_pr_demands_pl_options_pl_pay",
              "peasant_revenge_discuss_pr_demands_pl_options",
              "peasant_revenge_discuss_pr_demands_pl_pay_barter_line",
              "{=*}I'll pay {REPARATION}{GOLD_ICON}.", () => { return this.CapturerPartyLeaderDialogCondition() && this._hero_reparation_condition(); }, null, this, 100, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
              "peasant_revenge_discuss_pr_demands_pl_pay_line",
              "peasant_revenge_discuss_pr_demands_pl_pay_barter_line",
              "peasant_revenge_discuss_pr_demands_pl_pay_received_pay",
              "{=!}BARTER LINE - Covered by barter interface. Please do not remove these lines!",
              null, new ConversationSentence.OnConsequenceDelegate(this._player_barter_consequence), this, 100, null, null, null);

            /*NOT PAY*/
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_pr_demands_pl_options_not_pay",
              "peasant_revenge_discuss_pr_demands_pl_options",
              "peasant_revenge_discuss_pr_demands_pl_not_pay",
              "{=*}I'll not pay.", () => { return this.CapturerPartyLeaderDialogCondition(); }, null, this, 100,
              (out TextObject hintText) => { return this._hero_will_not_pay_reparation_on_clickable(_get_victim(), Hero.OneToOneConversationHero, out hintText); });

            /*OTHER AI PAY*/
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
              "peasant_revenge_discuss_pr_demands_pl_options_friend_pay",
              "peasant_revenge_discuss_pr_demands_pl_options",
              "peasant_revenge_discuss_pr_demands_friend_pay_choose",
              "{=PRev0065}I have friends, who will pay the reparation.",
              () => { return this.CapturerPartyLeaderDialogCondition() && !GetHeroSuportersWhoCouldPayUnpaidRansom(this._targetHero, _get_reparation_value()).IsEmpty(); },
              null, this, 110,
              new ConversationSentence.OnClickableConditionDelegate(this.peasant_revenge_criminal_has_suporters_clickable_condition), null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_lord",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_options",
             "{=*}Who will pay?[ib:convo_thinking]",
             null,
            null, this, 100, null, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_lord_0",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_options",
             "peasant_revenge_discuss_pr_demands_friend_pay_received",
             "{=*}{SAVER0.NAME}",
             () => { return _hero_has_supporter_condition(this._targetHero, _get_reparation_value(), 0); },
             () => { _pay_reparation(GetHeroSupporter(this._targetHero, _get_reparation_value(), 0), this.QuestGiver); }, this, 100, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_lord_1",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_options",
             "peasant_revenge_discuss_pr_demands_friend_pay_received",
             "{=*}{SAVER1.NAME}",
              () => { return _hero_has_supporter_condition(this._targetHero, _get_reparation_value(), 1); },
             () => { _pay_reparation(GetHeroSupporter(this._targetHero, _get_reparation_value(), 1), this.QuestGiver); }, this, 100, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_lord_2",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_options",
             "peasant_revenge_discuss_pr_demands_friend_pay_received",
             "{=*}{SAVER2.NAME}",
             () => { return _hero_has_supporter_condition(this._targetHero, _get_reparation_value(), 2); },
             () => { _pay_reparation(GetHeroSupporter(this._targetHero, _get_reparation_value(), 2), this.QuestGiver); }, this, 100, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_lord_3",
             "peasant_revenge_discuss_pr_demands_friend_pay_choose_options",
             "peasant_revenge_discuss_pr_demands_pl_options",
             "{=*}I'm thinking about something else.", () => { return this.CapturerPartyLeaderDialogCondition(); }, null, this, 90, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_pr_demands_friend_pay_received_success",
             "peasant_revenge_discuss_pr_demands_friend_pay_received",
             "close_window",
             "{=*}You have a generous friends.[if:convo_happy]",
             null,
             () => { base.AddLog(IssueSuccessText); }, this, 100, null, null, null);

            /*BLAME*/
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_pl_options_pl_blame",
             "peasant_revenge_discuss_pr_demands_pl_options",
             "peasant_revenge_discuss_pr_demands_pl_blame_ask_options",
             "{=*}I'm not a criminal...",
             () => { return this.CapturerPartyLeaderDialogCondition(); },
             null, this, 100,
             new ConversationSentence.OnClickableConditionDelegate(this.peasant_revenge_criminal_can_blame_clickable_condition),
             null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
            "peasant_revenge_discuss_pr_demands_pl_blame_ask_options_start",
            "peasant_revenge_discuss_pr_demands_pl_blame_ask_options",
            "peasant_revenge_discuss_pr_demands_pl_blame_options",
            "{=*}Who is then?[if:convo_thinking]",
            null, null, this, 100, null, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
            "peasant_revenge_discuss_pr_demands_pl_blame_choose_lord_0",
            "peasant_revenge_discuss_pr_demands_pl_blame_options",
            "peasant_revenge_player_accuse_start_persuasion",
            "{=*}{accuseD0.NAME}",
            () => { return _hero_can_accuse_condition(this._targetHero, 0); },
            () =>
            {
                //TODO: No ending here , add the ending after persuation.
                //TODO: Add this to other options.
                this._accusedHeroByTargetHero = get_prisoner_blamed(this._targetHero, 0);
                peasant_revenge_player_accuse_hero_consequence();
#if false
                    Hero hero_accused = get_prisoner_blamed(this._targetHero,0);
                    TextObject text = new TextObject("{=*}You blamed {accuseD0.LINK} for the crime.");
                    StringHelpers.SetCharacterProperties($"accuseD{0}",hero_accused.CharacterObject,text);
                    base.AddLog(text);
                    ExecuteHero(this.QuestGiver,hero_accused);
                    base.AddLog(IssueSuccessText);
#endif
            },
            this, 100, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
            "peasant_revenge_discuss_pr_demands_pl_blame_choose_lord_1",
            "peasant_revenge_discuss_pr_demands_pl_blame_options",
            "peasant_revenge_player_accuse_start_persuasion",
            "{=*}{accuseD1.NAME}",
            () => { return _hero_can_accuse_condition(this._targetHero, 1); },
            () =>
            {
                this._accusedHeroByTargetHero = get_prisoner_blamed(this._targetHero, 1);
                peasant_revenge_player_accuse_hero_consequence();
#if false
                    Hero hero_accused = get_prisoner_blamed(this._targetHero,1);
                    TextObject text = new TextObject("{=*}You blamed {accuseD1.LINK} for the crime.");
                    StringHelpers.SetCharacterProperties($"accuseD{1}",hero_accused.CharacterObject,text);
                    base.AddLog(text);
                    ExecuteHero(this.QuestGiver,hero_accused);
                    base.AddLog(IssueSuccessText);
#endif
            },
            this, 100, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
            "peasant_revenge_discuss_pr_demands_pl_blame_choose_lord_2",
            "peasant_revenge_discuss_pr_demands_pl_blame_options",
            "peasant_revenge_player_accuse_start_persuasion",
            "{=*}{accuseD2.NAME}",
            () => { return _hero_can_accuse_condition(this._targetHero, 2); },
            () =>
            {
                this._accusedHeroByTargetHero = get_prisoner_blamed(this._targetHero, 2);
                peasant_revenge_player_accuse_hero_consequence();
#if false
                    Hero hero_accused = get_prisoner_blamed(this._targetHero,2);
                    TextObject text = new TextObject("{=*}You blamed {accuseD2.LINK} for the crime.");
                    StringHelpers.SetCharacterProperties($"accuseD{2}",hero_accused.CharacterObject,text);
                    base.AddLog(text);
                    ExecuteHero(this.QuestGiver,hero_accused);
                    base.AddLog(IssueSuccessText);
#endif
            },
            this, 100, null, null);
            /*When cannot find proper prisoner, lets blame anybody*/
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
           "peasant_revenge_discuss_pr_demands_pl_blame_choose_lord_3",
           "peasant_revenge_discuss_pr_demands_pl_blame_options",
           "peasant_revenge_player_accuse_start_persuasion",
           "{=*}{accuseD0.NAME}",
           () =>
           {
               return _hero_can_accuse_prisoner_condition(Hero.MainHero, this._targetHero, 0) &&
               !_hero_can_accuse_condition(this._targetHero, 0);
           },
           () =>
           {
               this._accusedHeroByTargetHero = get_any_prisoner_to_be_blamed(Hero.MainHero, this._targetHero, 0);
               peasant_revenge_player_accuse_hero_consequence();
#if false
                   Hero hero_accused = get_any_prisoner_to_be_blamed(Hero.MainHero,this._targetHero,0);
                   TextObject text = new TextObject("{=*}You blamed {accuseD0.LINK} for the crime.");
                   StringHelpers.SetCharacterProperties($"accuseD{0}",hero_accused.CharacterObject,text);
                   base.AddLog(text);
                   ExecuteHero(this.QuestGiver,hero_accused);
                   base.AddLog(IssueSuccessText);
#endif
           },
           this, 100, null, null);

            // Player does not have anybody to blame.
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_pl_options_pl_blame_n",
             "peasant_revenge_discuss_pr_demands_pl_blame_options",
             "peasant_revenge_discuss_pr_demands_party_options",
             "{=*}I don't know. But it is not me.", () => { return this.CapturerPartyLeaderDialogCondition(); }, () =>
             {
                 while (_status.Remove(event_status.criminal_has_proof_failed)) ;
                 while (_status.Remove(event_status.criminal_has_proof_success)) ;
             }, this, 100, null);

            // Party leader asks again , because does not believe the player. Player can go back to previous menu.
            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
            "peasant_revenge_discuss_pr_demands_party_options_start",
            "peasant_revenge_discuss_pr_demands_party_options",
            "peasant_revenge_discuss_pr_demands_pl_options",
            "{=*}The peasant says it is you, and I beleave him.[ib:closed][if:convo_thinking]",
            () => { return _hero_beleave_the_peasant_is_right_condition(Hero.OneToOneConversationHero, this._targetHero, base.QuestGiver); },
            () => { _status.Add(event_status.criminal_has_proof_failed); }, this, 100, null, null, null);

            // Party leader doubt the peasant.
            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
            "peasant_revenge_discuss_pr_demands_party_options_start",
            "peasant_revenge_discuss_pr_demands_party_options",
            "peasant_revenge_discuss_pr_demands_pl_proof_options",
            "{=*}I doubt the peasant says, do you have any proof?[if:convo_mocking_aristocratic]",
            () => { return !_hero_beleave_the_peasant_is_right_condition(Hero.OneToOneConversationHero, this._targetHero, base.QuestGiver); },
            () =>
            {

            }, this, 100, null, null, null);

            // Player does not have any proof. Party leader will decide, if it is enough to let the player free.
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_pl_proof_options_0",
             "peasant_revenge_discuss_pr_demands_pl_proof_options",
             "peasant_revenge_discuss_pr_demands_pl_proof_none",
             "{=*}No. I don't have any.", () => { return true; }, null, this, 100, null);
            //Player starts persuasion to convince the party leader that the player is not the criminal.  //TODO: FINISH THE PERSUASION DIALOG FLOW
            PlayerDiscussRevengerDemandsDialogFlow.AddPlayerLine(
             "peasant_revenge_discuss_pr_demands_pl_proof_options_1",
             "peasant_revenge_discuss_pr_demands_pl_proof_options",
             "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start",
             "{=*}Yes!", () =>
             {
                 return true;
             }, () => { peasant_revenge_player_has_proof_consequence(); }, this, 100, null);

            //The Party leader ignore the peasant anyway without proof.
            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
           "peasant_revenge_discuss_pr_demands_pl_proof_none_0",
           "peasant_revenge_discuss_pr_demands_pl_proof_none",
           "close_window",
           "{=*}Anyway the peasant's opinion does not matter.[if:convo_approving]",
           () => { return (CheckConditions(Hero.OneToOneConversationHero, QuestGiver, _cfg.values.ai.lordTraitsApprovePeasantsPower) == false); },
           () =>
           {
               AddHeroIntoRevengerIgnoreList(Hero.OneToOneConversationHero);
               _status.Add(event_status.criminal_has_proof_success);
               TextObject text = IssueProofAskedText;
               StringHelpers.SetCharacterProperties("HERO", Hero.OneToOneConversationHero.CharacterObject, text);
               base.AddLog(text);
               base.AddLog(IssuePartialSuccessText);
           },
             this, 100, null, null, null);
            // The party leader does not get the proof.
            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
           "peasant_revenge_discuss_pr_demands_pl_proof_none_1",
           "peasant_revenge_discuss_pr_demands_pl_proof_none",
           "peasant_revenge_discuss_pr_demands_pl_options",
           "{=*}So unfortunate! Lets discuss other options.[if:convo_confused_annoyed]",
           () => { return CheckConditions(Hero.OneToOneConversationHero, QuestGiver, _cfg.values.ai.lordTraitsApprovePeasantsPower); },
           () => { _status.Add(event_status.criminal_has_proof_failed); }, this, 100, null, null, null);


            #region END

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
           "peasant_revenge_player_accuse_persuasion_ended_0",
           "peasant_revenge_player_accuse_persuasion_ended",
           "close_window",
           "{=*}Glad it ended here.[if:convo_happy]",
          () => { return _hero_can_accuse_condition(this._targetHero, 0); },
            () =>
            {
                Hero hero_accused = _status.Contains(event_status.accusation_success) ? this._accusedHeroByTargetHero : this._targetHero;
                TextObject text = new TextObject("{=*}You blamed {accuseD0.LINK} for the crime.");
                StringHelpers.SetCharacterProperties($"accuseD{0}", hero_accused.CharacterObject, text);
                base.AddLog(text);
                ExecuteHero(this.QuestGiver, hero_accused);

                if (_status.Contains(event_status.accusation_success))
                {
                    base.AddLog(IssueSuccessText);
                }
                else
                {
                    base.AddLog(IssueFailText);
                }
            }, this, 100, null, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_not_pay_answ",
                "peasant_revenge_discuss_pr_demands_pl_not_pay",
                "close_window",
                "{PL_NOT_PAY_LEADER_ANSW}",
                () =>
                {
                    return Hero.MainHero.CanDie(KillCharacterAction.KillCharacterActionDetail.Executed)
                    && _hero_will_not_pay_reparation_on_condition(_get_victim(), Hero.OneToOneConversationHero);
                },
                () =>
                {
                    if (_will_party_leader_let_the_criminal_die(_get_victim(), Hero.OneToOneConversationHero))
                    {
                        ExecuteHero(base.QuestGiver, _get_victim());
                        base.AddLog(IssueOwnerTravelCriminalKilledLogText);
                        base.AddLog(IssueFailText);
                    }
                    else
                    {
                        base.AddLog(IssueOwnerTravelCriminalDodgedTheRevengerLogText);
                        base.AddLog(IssueSuccessText);
                    }
                }, this, 100, null);


            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_pr_demands_pl_pay_received_pay_success",
             "peasant_revenge_discuss_pr_demands_pl_pay_received_pay",
             "close_window",
             "{=PRev0037}I'm pleased.[if:convo_happy]",
             new ConversationSentence.OnConditionDelegate(this.barter_successful_condition),
             () => { base.AddLog(IssueSuccessText); }, this, 100, null, null, null);

            PlayerDiscussRevengerDemandsDialogFlow.AddDialogLine(
             "peasant_revenge_discuss_pr_demands_pl_pay_received_pay_received_pay_fail",
             "peasant_revenge_discuss_pr_demands_pl_pay_received_pay",
             "peasant_revenge_discuss_pr_demands_pl_options",
             "{=PRev0036}So, what is now?[ib:closed][if:idle_angry]",
             () => !this.barter_successful_condition(),
             null, this, 100, null, null, null);


        }
        #endregion

        #region player discuss the proof of the innocence of the player

        private void GetPlayerDiscussNotGuiltyProofDialogFlow()
        {
            PlayerDiscussNotGuiltyProofDialogFlow = DialogFlow.CreateDialogFlow("peasant_revenge_discuss_pr_demands_pl_proof_persuade_start", 125);

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_started",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
                "{=!}{PARTY_LEADER_START_PERSUASION_LINE}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_start_proof_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_start_proof_on_consequence),
                this, 100, null, null, null);

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
               "peasant_revenge_discuss_pr_demands_pl_proof_persuade_rejected",
               "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
               "close_window",
               "{=!}{TRY_LATER_PERSUASION_LINE}",
               new ConversationSentence.OnConditionDelegate(this.peasant_revenge_discuss_pr_demands_pl_proof_persuade_rejected_on_condition),
               () =>
               {
                   this.proof_persuade_rejected_on_consequence();
                   leave_encounter_and_mission();
               },
               this, 100, null,
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_failed",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended",
                "{=!}{FAILED_PERSUASION_LINE}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_failed_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.proof_persuade_failed_on_consequence),
                this, 100, null,
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_success",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended",
                "{=PRev0128}You're right.",
                new ConversationSentence.OnConditionDelegate(ConversationManager.GetPersuasionProgressSatisfied),
                new ConversationSentence.OnConsequenceDelegate(this.proof_persuade_success_on_consequence),
                this, int.MaxValue, null,
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_attempt",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option",
                "{=*}So, what do you have to say in your defense?[if:convo_mocking_teasing]",
                () => { return persuade_not_failed_on_condition(); },
                null, this, 10, null, null, null);

            #region options

            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
               "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_0",
               "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option",
               "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_response",
               "{=!}{REVENGER_PERSUADE_OPTION_0}",
               () => { return this.persuasion_select_option_i_on_condition(0); },
               () => { persuasion_select_option_i_on_consequence(0, true); },
               this, 100,
               (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(0, out hintText); },
               () => { return this.persuasion_setup_option_i(0); },
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_1",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_response",
                "{=!}{REVENGER_PERSUADE_OPTION_1}",
                () => { return this.persuasion_select_option_i_on_condition(1); },
                () => { persuasion_select_option_i_on_consequence(1, true); },
                 this, 100,
                (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(1, out hintText); },
                () => { return this.persuasion_setup_option_i(1); },
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_2",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_response",
                "{=!}{REVENGER_PERSUADE_OPTION_2}",
                () => { return this.persuasion_select_option_i_on_condition(2); },
                () => { persuasion_select_option_i_on_consequence(2, true); },
                this, 100,
                (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(2, out hintText); },
                () => { return this.persuasion_setup_option_i(2); },
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            #endregion

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_reaction",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_select_option_response",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_start_reservation",
                "{=*}{PERSUASION_REACTION}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_selected_option_response_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_selected_option_response_on_consequence),
                this, 100, null, null, null);

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended_success",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended",
                "close_window",
                "{=*}{PROOF_PERSUASION_REACTION}",
                () =>
                {
                    MBTextManager.SetTextVariable("PROOF_PERSUASION_REACTION", new TextObject("{=*}I agree.[if:convo_approving]"), false);
                    return _status.Contains(event_status.criminal_has_proof_success);
                },
                null, this, 100, null, null, null);

            PlayerDiscussNotGuiltyProofDialogFlow.AddDialogLine(
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended_failed",
                "peasant_revenge_discuss_pr_demands_pl_proof_persuade_ended",
                "peasant_revenge_discuss_pr_demands_pl_options",
                "{=*}{PROOF_PERSUASION_REACTION}",
                () =>
                {
                    MBTextManager.SetTextVariable("PROOF_PERSUASION_REACTION", new TextObject("{=*}I disagree.[if:convo_grave]"), false);
                    return _status.Contains(event_status.criminal_has_proof_failed);
                },
                null, this, 100, null, null, null);
        }

        private void proof_persuade_success_on_consequence()
        {
            AddHeroIntoRevengerIgnoreList(Hero.OneToOneConversationHero);
            _status.Add(event_status.criminal_has_proof_success);
            TextObject text = IssueProofAskedText;
            StringHelpers.SetCharacterProperties("HERO", Hero.OneToOneConversationHero.CharacterObject, text);
            base.AddLog(text);
            base.AddLog(IssuePartialSuccessText);
            ConversationManager.EndPersuasion();
        }

        private void proof_persuade_failed_on_consequence()
        {
            _status.Add(event_status.criminal_has_proof_failed);
            TextObject text = IssueProofAskedText;
            StringHelpers.SetCharacterProperties("HERO", Hero.OneToOneConversationHero.CharacterObject, text);
            base.AddLog(text);
            base.AddLog(IssuePartialFailText);
            ConversationManager.EndPersuasion();
        }

        private void proof_persuade_rejected_on_consequence()
        {
            _status.Add(event_status.criminal_has_proof_failed);
            ConversationManager.EndPersuasion();
        }

        private bool peasant_revenge_discuss_pr_demands_pl_proof_persuade_refuse_on_condition()
        {
            return _status.Contains(event_status.criminal_has_proof_failed);   // TODO: Add correct reasons for refusal here.
        }

        private bool peasant_revenge_discuss_pr_demands_pl_proof_persuade_rejected_on_condition()
        {
            if (peasant_revenge_discuss_pr_demands_pl_proof_persuade_refuse_on_condition())
            {
                MBTextManager.SetTextVariable("TRY_LATER_PERSUASION_LINE", this._task.TryLaterLine, false);
                return true;
            }
            return false;
        }

        private bool persuasion_start_proof_on_condition()
        {
            if (this._task.Options.Count > 0)
            {
                TextObject textObject = new TextObject("{=*}{COMMENT_LINE}", null);
                textObject.SetTextVariable("COMMENT_LINE", new TextObject("{=*}I'm listening.[ib:normal][if:convo_calm_friendly]", null));
                MBTextManager.SetTextVariable("PARTY_LEADER_START_PERSUASION_LINE", textObject, false);
                return true;
            }
            return false;
        }

        private void persuasion_start_proof_on_consequence()
        {
            ConversationManager.StartPersuasion(1f, 1f, 0f, 1f, 1f, 0f, PersuasionDifficulty.Hard);
        }

        private void peasant_revenge_player_has_proof_consequence()
        {
            _task = GetPersuasionTask(1);
            _task.UnblockAllOptions();
        }


        #endregion

        #region player accuse hero persuation



        private void GetPlayerAccuseHeroPersuasionDialogFlow()
        {
            PlayerAccuseHeroPersuasionDialogFlow = DialogFlow.CreateDialogFlow("peasant_revenge_player_accuse_start_persuasion", 125);

            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
                "peasant_revenge_player_accuse_started",
                "peasant_revenge_player_accuse_start_persuasion",
                "peasant_revenge_player_accuse_persuasion_start_reservation",
                "{=!}{PARTY_LEADER_START_PERSUASION_LINE}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_start_captured_player_accuse_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_start_captured_player_accuse_on_consequence),
                this, 100, null, null, null);

            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
               "peasant_revenge_player_accuse_persuasion_rejected",
               "peasant_revenge_player_accuse_persuasion_start_reservation",
               "close_window",
               "{=!}{TRY_LATER_PERSUASION_LINE}",
               new ConversationSentence.OnConditionDelegate(this.persuasion_start_captured_player_accuse_persuasion_rejected_on_condition),
               () =>
               {
                   this.persuasion_rejected_on_consequence();
                   leave_encounter_and_mission();
               },
               this, 100, null,
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
               new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
                "peasant_revenge_player_accuse_persuasion_failed",
                "peasant_revenge_player_accuse_persuasion_start_reservation",
                "peasant_revenge_player_accuse_persuasion_ended",
                "{=!}{FAILED_PERSUASION_LINE}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_failed_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_failed_on_consequence),
                this, 100, null,
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
                "peasant_revenge_player_accuse_persuasion_success",
                "peasant_revenge_player_accuse_persuasion_start_reservation",
                "peasant_revenge_player_accuse_persuasion_ended",
                "{=PRev0128}You're right.",
                new ConversationSentence.OnConditionDelegate(ConversationManager.GetPersuasionProgressSatisfied),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_success_on_consequence),
                this, int.MaxValue, null,
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));

            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
                "peasant_revenge_player_accuse_persuasion_attempt",
                "peasant_revenge_player_accuse_persuasion_start_reservation",
                "peasant_revenge_player_accuse_persuasion_select_option",
                "{=PRev0129}What's there to discuss?",
                () => { return persuade_not_failed_on_condition(); },
                null, this, 10, null, null, null);

            #region OPTIONS           
            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                    "peasant_revenge_player_accuse_persuasion_select_option_0",
                    "peasant_revenge_player_accuse_persuasion_select_option",
                    "peasant_revenge_player_accuse_persuasion_select_option_response",
                    "{=!}{REVENGER_PERSUADE_OPTION_0}",
                    () => { return this.persuasion_select_option_i_on_condition(0); },
                    () => { persuasion_select_option_i_on_consequence(0); },
                    this, 100,
                    (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(0, out hintText); },
                    () => { return this.persuasion_setup_option_i(0); },
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));
            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                    "peasant_revenge_player_accuse_persuasion_select_option_1",
                    "peasant_revenge_player_accuse_persuasion_select_option",
                    "peasant_revenge_player_accuse_persuasion_select_option_response",
                    "{=!}{REVENGER_PERSUADE_OPTION_1}",
                    () => { return this.persuasion_select_option_i_on_condition(1); },
                    () => { persuasion_select_option_i_on_consequence(1); },
                    this, 100,
                    (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(1, out hintText); },
                    () => { return this.persuasion_setup_option_i(1); },
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));
            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                    "peasant_revenge_player_accuse_persuasion_select_option_2",
                    "peasant_revenge_player_accuse_persuasion_select_option",
                    "peasant_revenge_player_accuse_persuasion_select_option_response",
                    "{=!}{REVENGER_PERSUADE_OPTION_2}",
                    () => { return this.persuasion_select_option_i_on_condition(2); },
                    () => { persuasion_select_option_i_on_consequence(2); },
                    this, 100,
                    (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(2, out hintText); },
                    () => { return this.persuasion_setup_option_i(2); },
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                    new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));
            PlayerAccuseHeroPersuasionDialogFlow.AddPlayerLine(
                   "peasant_revenge_player_accuse_persuasion_select_option_3",
                   "peasant_revenge_player_accuse_persuasion_select_option",
                   "peasant_revenge_player_accuse_persuasion_select_option_response",
                   "{=!}{REVENGER_PERSUADE_OPTION_3}",
                   () => { return this.persuasion_select_option_i_on_condition(3); },
                   () => { persuasion_select_option_i_on_consequence(3); },
                   this, 100,
                   (out TextObject hintText) => { return this.persuasion_clickable_option_i_on_condition(3, out hintText); },
                   () => { return this.persuasion_setup_option_i(3); },
                   new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsMainHero),
                   new ConversationSentence.OnMultipleConversationConsequenceDelegate(this.IsPlayersCapturerHero));
            #endregion
            //RESPONSE
            PlayerAccuseHeroPersuasionDialogFlow.AddDialogLine(
                "peasant_revenge_player_accuse_persuasion_select_option_reaction",
                "peasant_revenge_player_accuse_persuasion_select_option_response",
                "peasant_revenge_player_accuse_persuasion_start_reservation",
                "{=*}{PERSUASION_REACTION}",
                new ConversationSentence.OnConditionDelegate(this.persuasion_selected_option_response_on_condition),
                new ConversationSentence.OnConsequenceDelegate(this.persuasion_selected_option_response_on_consequence),
                this, 100, null, null, null);
        }

        private bool persuasion_selected_option_response_on_condition()
        {
            PersuasionOptionResult item = ConversationManager.GetPersuasionChosenOptions().Last<Tuple<PersuasionOptionArgs, PersuasionOptionResult>>().Item2;
            MBTextManager.SetTextVariable("PERSUASION_REACTION", PersuasionHelper.GetDefaultPersuasionOptionReaction(item), false);
            if (item == PersuasionOptionResult.CriticalFailure)
            {
                this._task.BlockAllOptions();
            }
            return true;
        }

        private void persuasion_selected_option_response_on_consequence()
        {
            Tuple<PersuasionOptionArgs, PersuasionOptionResult> tuple = ConversationManager.GetPersuasionChosenOptions().Last<Tuple<PersuasionOptionArgs, PersuasionOptionResult>>();
            float difficulty = Campaign.Current.Models.PersuasionModel.GetDifficulty(PersuasionDifficulty.Medium);
            float moveToNextStageChance;
            float blockRandomOptionChance;
            Campaign.Current.Models.PersuasionModel.GetEffectChances(tuple.Item1, out moveToNextStageChance, out blockRandomOptionChance, difficulty);
            this._task.ApplyEffects(moveToNextStageChance, blockRandomOptionChance);
        }

        private bool persuasion_start_captured_player_accuse_on_condition()
        {
            if (this._task.Options.Count > 0)
            {
                TextObject textObject = new TextObject("{=*}{COMMENT_LINE}", null);
                textObject.SetTextVariable("COMMENT_LINE", new TextObject("{=*}Is it true?[ib:closed][if:convo_thinking]", null));
                MBTextManager.SetTextVariable("PARTY_LEADER_START_PERSUASION_LINE", textObject, false);
                return true;
            }
            return false;
        }

        private bool persuasion_select_option_i_on_condition(int option_index)
        {
            if (this._task.Options.Count > 0)
            {
                TextObject textObject = new TextObject("{=*}{OPTION_LINE} {SUCCESS_CHANCE}", null);
                textObject.SetTextVariable("SUCCESS_CHANCE", PersuasionHelper.ShowSuccess(this._task.Options.ElementAt(option_index), false));
                textObject.SetTextVariable("OPTION_LINE", this._task.Options.ElementAt(option_index).Line);
                string option_string = $"REVENGER_PERSUADE_OPTION_{option_index}";
                MBTextManager.SetTextVariable(option_string, textObject, false);
                return true;
            }
            return false;
        }

        private void persuasion_select_option_i_on_consequence(int option_index, bool blockaAllOptions)
        {
            if (this._task.Options.Count > 0)
            {
                if (blockaAllOptions)
                {
                    this._task.BlockAllOptions();
                }
                else
                {
                    this._task.Options[option_index].BlockTheOption(true);
                }
            }
        }

        private void persuasion_select_option_i_on_consequence(int option_index)
        {
            if (this._task.Options.Count > 0)
            {
                this._task.Options[option_index].BlockTheOption(true);
            }
        }

        private bool persuasion_clickable_option_i_on_condition(int option_index, out TextObject hintText)
        {
            hintText = new TextObject("{=9ACJsI6S}Blocked", null);
            if (this._task.Options.Count > 0)
            {
                hintText = this._task.Options.ElementAt(option_index).IsBlocked ? hintText : TextObject.GetEmpty();
                return !this._task.Options.ElementAt(option_index).IsBlocked;
            }
            return false;
        }

        private PersuasionOptionArgs persuasion_setup_option_i(int option_index)
        {
            return this._task.Options.ElementAt(option_index);
        }

        private void persuasion_success_on_consequence()
        {
            _status.Add(event_status.accusation_success);
            ConversationManager.EndPersuasion();
        }

        private void persuasion_failed_on_consequence()
        {
            _status.Add(event_status.accusation_fail);
            ConversationManager.EndPersuasion();
        }

        private void persuasion_rejected_on_consequence()
        {
            _status.Add(event_status.accusation_fail);
            ConversationManager.EndPersuasion();
        }

        private bool persuade_not_failed_on_condition()
        {
            return !persuasion_failed_on_condition() && !ConversationManager.GetPersuasionProgressSatisfied();
        }

        private bool persuasion_failed_on_condition()
        {
            if (_task.Options.All((PersuasionOptionArgs x) => x.IsBlocked) && !ConversationManager.GetPersuasionProgressSatisfied())
            {
                MBTextManager.SetTextVariable("FAILED_PERSUASION_LINE", _task.FinalFailLine, false);
                return true;
            }
            return false;
        }

        private bool persuasion_start_captured_player_accuse_persuasion_refuse_on_condition()
        {
            return false;// TODO: Add correct reasons for refusal here.//get_party_leader_persuaded_count()> lordCanTryAsManyTimesToPersuadeThePartyLeader;
        }

        private bool persuasion_start_captured_player_accuse_persuasion_rejected_on_condition()
        {
            if (persuasion_start_captured_player_accuse_persuasion_refuse_on_condition())
            {
                MBTextManager.SetTextVariable("TRY_LATER_PERSUASION_LINE", this._task.TryLaterLine, false);
                return true;
            }
            return false;
        }

        private void persuasion_start_captured_player_accuse_on_consequence()
        {
            ConversationManager.StartPersuasion(1f, 1f, 0f, 1f, 1f, 0f, PersuasionDifficulty.Hard);
        }

        /// <summary>
        /// Getting the persuasion task.
        /// </summary>
        private void peasant_revenge_player_accuse_hero_consequence()
        {
            _task = GetPersuasionTask(0);
            _task.UnblockAllOptions();
        }


        private TextObject GetAccuseLineByRelations(Hero hero, Hero accusedhero, Hero accuser)
        {
            TextObject text = new TextObject("{=*}{ACCUSE_LINE_BY_RELATIONS}");




            return text;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="hero"></param>
        /// <param name="trait"></param>
        /// <returns></returns>
        private TextObject GetAccuseLineByTrait(Hero hero, TraitObject trait)
        {
            TextObject text = new TextObject("{=*}{ACCUSE_LINE_BY_TRAIT}");

            //TODO: find the major traits and select the string lines.
            //TODO: selection of lines should depend on player's knowledge about the hero one is accusing. 

            int level = hero.GetTraitLevel(trait);

            if (trait == DefaultTraits.Honor)
            {
                if (level > 0)
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} thinks only how much honor {?ACCUSEDHERO.GENDER}she{?}he{\\?} will get from looting.", null);
                }
                else
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME}'s disrespect and disobedience is a shame to all.", null);
                }
            }

            if (trait == DefaultTraits.Valor)
            {
                if (level > 0)
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} courage have led us to this tragedy.", null);
                }
                else
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME}'s is brave only when fighting the peasants.", null);
                }
            }

            if (trait == DefaultTraits.Mercy)
            {
                if (level > 0)
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} have not showed kindness to poor peasants.", null);
                }
                else
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} is a cruel and bloodthirsty bastard.", null);
                }
            }

            if (trait == DefaultTraits.Generosity)
            {
                if (level > 0)
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} plundered the countryside to get charity for {?ACCUSEDHERO.GENDER}her{?}his{\\?} peasants.", null);
                }
                else
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} is selfish and greedy crook.", null);
                }
            }

            if (trait == DefaultTraits.Calculating)
            {
                if (level > 0)
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME} planed all the looting.", null);
                }
                else
                {
                    text = new TextObject("{=*}{ACCUSEDHERO.NAME}'s crazy decisions took many souls.", null);
                }
            }

            StringHelpers.SetCharacterProperties("ACCUSEDHERO", hero.CharacterObject, text, false);

            return text;
        }

        private PersuasionTask GetPersuasionTask(int task_index)
        {
            PersuasionTask persuasionTask = new PersuasionTask(0);

            persuasionTask.FinalFailLine = new TextObject("{=PRev0131}I think...[ib:thinking]", null);
            persuasionTask.TryLaterLine = new TextObject("{=PRev0078}I do not have time to talk right now.[rf:idle_angry][ib:closed][if:idle_angry]", null);
            persuasionTask.SpokenLine = new TextObject("{=PRev0130}Maybe...", null);

            if (task_index == 0)
            {
                ///         * Target hero blame accused hero traits.
                ///         * Target hero blame accused hero relations with raided village clan.
                ///         * Target hero blame accused hero relations with raided notable.
                ///         * Target hero blame the clan/kingdom decision.
                ///         * Try sound convincing.

                List<PeasantRevengeConfiguration.TraitAndValue> testtraits = new List<PeasantRevengeConfiguration.TraitAndValue>();

                PersuasionOptionArgs option0 = new PersuasionOptionArgs(DefaultSkills.Leadership, DefaultTraits.Valor, TraitEffect.Positive,
                        GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, testtraits),
                        false, GetAccuseLineByTrait(Hero.OneToOneConversationHero, DefaultTraits.Valor), null, false, false, false);
                persuasionTask.AddOptionToTask(option0);

                PersuasionOptionArgs option1 = new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Mercy, TraitEffect.Positive,
                        GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, testtraits),
                        false, GetAccuseLineByTrait(Hero.OneToOneConversationHero, DefaultTraits.Mercy), null, false, false, false);
                persuasionTask.AddOptionToTask(option1);

                PersuasionOptionArgs option2 = new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Honor, TraitEffect.Negative,
                        GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, testtraits),
                        false, GetAccuseLineByTrait(Hero.OneToOneConversationHero, DefaultTraits.Honor), null, false, false, false);
                persuasionTask.AddOptionToTask(option2);

                PersuasionOptionArgs option3 = new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Generosity, TraitEffect.Positive,
                        GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, testtraits),
                        false, GetAccuseLineByTrait(Hero.OneToOneConversationHero, DefaultTraits.Generosity), null, false, false, false);
                persuasionTask.AddOptionToTask(option3);

                PersuasionOptionArgs option4 = new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Calculating, TraitEffect.Positive,
                        GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, testtraits),
                        false, GetAccuseLineByTrait(Hero.OneToOneConversationHero, DefaultTraits.Calculating), null, false, false, false);
                persuasionTask.AddOptionToTask(option4);
            }
            else if (task_index == 1)
            {
                //TODO: check traits configurration in cfg.
                PersuasionOptionArgs option0 = new PersuasionOptionArgs(DefaultSkills.Steward, DefaultTraits.Trader, TraitEffect.Positive,
                    GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, GetTraitsAndValuesByTaskAndOption(3, 0)),
                    false, new TextObject("{=*}I would never attack the peasants, who are a great asset.", null), null, false, false, false);
                persuasionTask.AddOptionToTask(option0);
                PersuasionOptionArgs option1 = new PersuasionOptionArgs(DefaultSkills.Medicine, DefaultTraits.Mercy, TraitEffect.Positive,
                    GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, GetTraitsAndValuesByTaskAndOption(3, 1)),
                    false, new TextObject("{=*}I have a soft spot for the peasants and their struggles.", null), null, false, false, false);
                persuasionTask.AddOptionToTask(option1);
                PersuasionOptionArgs option2 = new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Honor, TraitEffect.Positive,
                     GetPersuationArgumentStrength(Hero.OneToOneConversationHero.CharacterObject, GetTraitsAndValuesByTaskAndOption(3, 2)),
                    false, new TextObject("{=*}I will not harm the peasants, as they are loyal subjects.", null), null, false, false, false);
                persuasionTask.AddOptionToTask(option2);
            }

            return persuasionTask;
        }

        private PersuasionArgumentStrength GetPersuationArgumentStrength(CharacterObject target_hero, List<PeasantRevengeConfiguration.TraitAndValue> traits_and_values)
        {
            int valor = 0, mercy = 0, honor = 0, generosity = 0, calculating = 0;

            foreach (PeasantRevengeConfiguration.TraitAndValue tv in traits_and_values)
            {
                switch (tv.trait)
                {
                    case "Valor":
                        valor = tv.value;
                        break;
                    case "Mercy":
                        mercy = tv.value;
                        break;
                    case "Honor":
                        honor = tv.value;
                        break;
                    case "Generosity":
                        generosity = tv.value;
                        break;
                    case "Calculating":
                        calculating = tv.value;
                        break;
                    default:
                        break;
                }
            }

            Tuple<TraitObject, int>[] traitCorrelations = this.GetTraitCorrelations(valor, mercy, honor, generosity, calculating);
            PersuasionArgumentStrength argstr = Campaign.Current.Models.PersuasionModel.GetArgumentStrengthBasedOnTargetTraits(target_hero, traitCorrelations); // how much argument trait tuple correlates with npc and player  

            PersuasionDifficulty min_difficulty = PersuasionDifficulty.Medium;

            PersuasionDifficulty difficulty = GetStartPersuasionDifficulty(Hero.MainHero, target_hero.HeroObject, min_difficulty);

            argstr = argstr - (difficulty - min_difficulty);

            if (argstr < PersuasionArgumentStrength.ExtremelyHard)
            {
                argstr = PersuasionArgumentStrength.ExtremelyHard;
            }
            else if (argstr > PersuasionArgumentStrength.ExtremelyEasy)
            {
                argstr = PersuasionArgumentStrength.ExtremelyEasy;
            }

            return argstr;
        }

        private Tuple<TraitObject, int>[] GetTraitCorrelations(int valor = 0, int mercy = 0, int honor = 0, int generosity = 0, int calculating = 0)
        {
            return new Tuple<TraitObject, int>[]
            {
                new Tuple<TraitObject, int>(DefaultTraits.Valor, valor),
                new Tuple<TraitObject, int>(DefaultTraits.Mercy, mercy),
                new Tuple<TraitObject, int>(DefaultTraits.Honor, honor),
                new Tuple<TraitObject, int>(DefaultTraits.Generosity, generosity),
                new Tuple<TraitObject, int>(DefaultTraits.Calculating, calculating)
            };
        }

        private PersuasionDifficulty GetStartPersuasionDifficulty(Hero hero_initiator, Hero hero_target, PersuasionDifficulty min_difficulty)
        {
            PersuasionDifficulty diff = min_difficulty;

            //TODO: add traits.
            bool have_traits = CfgParser.hero_trait_list_condition(hero_initiator, "", out string parse_error, hero_target);

            if (!have_traits)
            {
                diff += 1;
            }

            if (hero_initiator.MapFaction != hero_target.MapFaction)
            {
                diff += 1;
            }

            if (hero_initiator.MapFaction.IsAtWarWith(hero_target.MapFaction))
            {
                diff += 1;
            }

            int relation = hero_target.GetRelation(hero_initiator);

            if (relation < 0)
            {
                diff += 1;
            }
            else if (relation > 20)
            {
                diff -= 1;
            }

            if (hero_target.IsEnemy(hero_initiator))
            {
                diff += 1;
            }
            else if (hero_target.IsFriend(hero_initiator))
            {
                diff -= 1;
            }

            if (diff > PersuasionDifficulty.Impossible)
            {
                diff = PersuasionDifficulty.Impossible;
            }

            return diff;
        }

        private bool IsPlayersCapturerHero(IAgent agent)
        {
            if (agent == null || agent.Character == null)
                return false;

            if (Hero.OneToOneConversationHero != null &&
                Hero.OneToOneConversationHero.PartyBelongedToAsPrisoner != null &&
                Hero.OneToOneConversationHero == Hero.OneToOneConversationHero.PartyBelongedToAsPrisoner.LeaderHero)
                return false;
            return agent.Character == Hero.OneToOneConversationHero.CharacterObject;
        }

        private bool IsQuestGiverHero(Hero hero)
        {
            if (hero == null)
                return false;

            if (!(Hero.OneToOneConversationHero != null && (Hero.OneToOneConversationHero.IsHeadman || Hero.OneToOneConversationHero.IsRuralNotable)))
                return false;
            bool quest_giver = hero.CharacterObject == this.QuestGiver.CharacterObject && hero.CharacterObject == Hero.OneToOneConversationHero.CharacterObject;
            return quest_giver;
        }

        private bool IsNotableHero(IAgent agent)
        {
            if (agent == null || agent.Character == null)
                return false;

            if (!(Hero.OneToOneConversationHero != null && (Hero.OneToOneConversationHero.IsHeadman || Hero.OneToOneConversationHero.IsRuralNotable)))
                return false;
            return agent.Character == Hero.OneToOneConversationHero.CharacterObject;
        }

        private bool IsMainHero(IAgent agent)
        {
            if (agent == null || agent.Character == null)
                return false;
            return agent.Character == CharacterObject.PlayerCharacter;
        }

        private bool IsTargetHero(Hero hero)
        {
            if (_targetHero == null || hero != _targetHero || Hero.OneToOneConversationHero != _targetHero)
                return false;

            foreach (QuestBase quest in Campaign.Current.QuestManager.Quests)
            {
                if (quest is NotableWantRevengeQuest revengeQuest && revengeQuest._targetHero == _targetHero)
                {
                    return ReferenceEquals(revengeQuest, this);
                }
            }

            return false;
        }

        private void leave_encounter_and_mission()
        {
            if (PlayerEncounter.Current == null)
                return;
            PlayerEncounter.LeaveEncounter = true;
            if (PlayerEncounter.InsideSettlement)
                if (CampaignMission.Current != null)
                    CampaignMission.Current.EndMission();
        }

        #endregion

        private Hero get_first_companion()
        {
            TroopRoster troopsLordParty = MobileParty.MainParty.MemberRoster;
            for (int j = 0; j < troopsLordParty.Count; j++)
            {
                CharacterObject troop = troopsLordParty.GetCharacterAtIndex(j);
                if (troop.IsHero && !troop.IsPlayerCharacter)
                {
                    return troop.HeroObject;
                }
            }
            return null;
        }

        private bool peasant_revenge_get_executioner_companion_condition()
        {
            Hero companion = get_first_companion();
            if (companion != null)
            {
                StringHelpers.SetCharacterProperties("EXECUTIONER", companion.CharacterObject);
                return true;
            }
            return false;
        }

        private bool peasant_revenge_criminal_can_blame_clickable_condition(out TextObject textObject)
        {
            textObject = new TextObject("", null);
            return true;
        }

        private bool peasant_revenge_criminal_has_suporters_clickable_condition(out TextObject textObject)
        {
            List<Hero> saver = GetHeroSuportersWhoCouldPayUnpaidRansom(this._targetHero, _get_reparation_value());
            bool start = !saver.IsEmpty();
            if (saver.Count() == 1)
            {
                textObject = new TextObject("{=PRev0066}{SAVER.NAME} will support you.");
                StringHelpers.SetCharacterProperties("SAVER", saver.First().CharacterObject, textObject, false);
            }
            else
            {
                textObject = new TextObject("{=PRev0067}{SUPPORTERCOUNT} heroes can support you.");
                MBTextManager.SetTextVariable("SUPPORTERCOUNT", (float)saver.Count());
            }

            return start;
        }

        private List<Hero> GetHeroSuportersWhoCouldPayUnpaidRansom(Hero hero, int goldNeeded)
        {
            List<Hero> list = new List<Hero>();

            float criminalHeroFromClanSuporterMinimumAge = 5f;
            int criminalHeroFromClanSuporterMinimumRelation = -90;

            if (hero.Clan != null)
            {
                list.AddRange(hero.Clan.Heroes.Where((x) =>
                 x != hero &&
                 x.Gold >= goldNeeded &&
                 x.IsAlive &&
                 x.Age >= criminalHeroFromClanSuporterMinimumAge && !x.IsEnemy(hero) &&
                 x.GetRelation(hero) >= criminalHeroFromClanSuporterMinimumRelation &&
                (// if not relative, friend or clan leader                 
                  x.Children.Contains(hero) || hero.Children.Contains(x) || (x.IsFriend(hero)) // TODO: What about other relatives?
                )).ToList());
            }

            return list;
        }

        Hero GetHeroSupporter(Hero hero, int goldNeeded, int hero_index)
        {
            List<Hero> hero_list = GetHeroSuportersWhoCouldPayUnpaidRansom(hero, goldNeeded);

            if (hero_list.Count > hero_index)
            {
                return hero_list[hero_index];
            }
            return null;
        }

        bool _hero_has_supporter_condition(Hero hero, int goldNeeded, int index)
        {
            Hero hero_supporter = GetHeroSupporter(hero, goldNeeded, index);
            if (hero_supporter == null)
            {
                return false;
            }

            StringHelpers.SetCharacterProperties($"SAVER{index}", hero_supporter.CharacterObject);
            return true;
        }

        bool hero_would_accept_reparation_from_others_instead_of_criminal(Hero hero, Hero criminal)
        {
            bool reparation_is_ccepted =
                   (hero.GetTraitLevel(DefaultTraits.Honor) < 0 || hero.IsHumanPlayerCharacter) && hero.GetRelation(criminal) >= -10;

            bool AICompletedTheQuest = base.JournalEntries.Any(x => x.LogText.Equals(IssueAICompletedTheQuestText));

            if (reparation_is_ccepted)
            {
                if (AICompletedTheQuest)
                {
                    if (_status.Contains(event_status.criminal_paid)
                   || _status.Contains(event_status.party_paid)
                   || _status.Contains(event_status.clan_paid)
                   || _status.Contains(event_status.kingdom_paid))
                    {
                        MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR_ACC",
                        new TextObject("{=*}The reparation has been paid already, but I accept your generosity.[if:convo_approving][ib:normal]"), false);
                    }
                    else if (_status.Contains(event_status.criminal_killed))
                    {
                        MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR_ACC",
                        new TextObject("{=*}I accept your gold.[if:convo_evil_smile][ib:normal]"), false);
                    }
                }
                else
                {
                    MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR_ACC",
                       new TextObject("{=PRev0037}I'm pleased.[if:convo_happy]"), false);
                }
            }
            else
            {
                if (AICompletedTheQuest)
                {
                    if (_status.Contains(event_status.criminal_paid)
                    || _status.Contains(event_status.party_paid)
                    || _status.Contains(event_status.clan_paid)
                    || _status.Contains(event_status.kingdom_paid))
                    {
                        MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR",
                        new TextObject("{=*}The reparation has been paid already.[if:convo_approving][ib:closed]"), false);
                    }
                    else if (_status.Contains(event_status.criminal_killed))
                    {
                        MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR",
                        new TextObject("{=*}I do not need your gold.[if:convo_confused_annoyed][ib:closed]"), false);
                    }
                }
                else if (hero.GetTraitLevel(DefaultTraits.Honor) > 0)
                {
                    MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR",
                    new TextObject("{=*}No, I'll not accept your proposal. Criminal must pay the price.[if:convo_furious][ib:warrior]"), false);
                }
                else if (hero.GetTraitLevel(DefaultTraits.Calculating) > 0)
                {
                    MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR",
                    new TextObject("{=*}No, I must be sure the raiding is stopped.[if:convo_thinking]"), false);
                }
                else
                {
                    MBTextManager.SetTextVariable("PL_PAY_INSTEAD_OF_CR",
                   new TextObject("{=*}No, I'll not accept your proposal.[if:idle_angry][ib:convo_closed]"), false);
                }
            }

            return reparation_is_ccepted;
        }

        private Hero get_companion_blamed(Hero hero, int index)
        {
            int N = hero.PartyBelongedTo.MemberRoster.Count;

            var companions = hero.Clan.Companions.Where((x) =>
                  x != null &&
                  x.Clan != null &&
                  x != hero &&
                  x.Clan == hero.Clan &&
                  x.PartyBelongedTo != null &&
                  x.PartyBelongedTo == hero.PartyBelongedTo);

            if (companions != null && !companions.IsEmpty())
            {
                if (companions.Count() > index)
                {
                    return companions.ElementAt(index);
                }
            }
            return null;
        }

        /// <summary>
        /// Returns prisoner from party where hero is inprisoned
        /// </summary>
        /// <param name="hero">blamer hero</param>
        /// <returns></returns>
        private Hero get_prisoner_blamed(Hero hero, int index)
        {
            if (hero == null
                || hero.PartyBelongedToAsPrisoner == null
                || hero.PartyBelongedToAsPrisoner.PrisonerHeroes == null
                || hero.PartyBelongedToAsPrisoner.PrisonerHeroes.IsEmpty())
                return null;

            bool criminalWillBlameOtherLordForTheCrime =
                    hero.GetTraitLevel(DefaultTraits.Honor) <= 0 || hero.IsHumanPlayerCharacter;

            var prisoners = hero.PartyBelongedToAsPrisoner.PrisonerHeroes.Where((x) =>
                  x != null &&
                  x.HeroObject != null &&
                  x.HeroObject.Clan != null &&
                  !x.HeroObject.Clan.IsAtWarWith(hero.Clan) && /*TODO: lets allow to blame */
                  x.HeroObject != hero &&
                  criminalWillBlameOtherLordForTheCrime &&
                  (x.HeroObject.Clan == hero.Clan || x.HeroObject.Clan.Kingdom == hero.Clan.Kingdom));

            if (prisoners == null || prisoners.IsEmpty()) // if empty , try to blame some random prisoner
            {
                prisoners = hero.PartyBelongedToAsPrisoner.PrisonerHeroes.Where((x) =>
                x != null &&
                x.HeroObject != null &&
                x.HeroObject.Clan != null &&
                x.HeroObject != hero &&
                criminalWillBlameOtherLordForTheCrime);
            }

            if (prisoners != null && !prisoners.IsEmpty())
            {
                if (prisoners.Count() > index)
                {
                    return prisoners.ElementAt(index).HeroObject;
                }
            }
            return null;
        }

        bool _hero_can_accuse_condition(Hero hero, int index)
        {
            Hero hero_accused = get_prisoner_blamed(hero, index);
            if (hero_accused == null)
            {
                return false;
            }

            StringHelpers.SetCharacterProperties($"accuseD{index}", hero_accused.CharacterObject);
            return true;
        }


        private Hero get_any_prisoner_to_be_blamed(Hero hero, Hero prisoner, int index)
        {
            if (hero == null || hero.PartyBelongedTo == null || hero.PartyBelongedTo.Party == null)
                return null;

            var prisoners = hero.PartyBelongedTo.Party.PrisonerHeroes.Where((x) =>
                 x != null &&
                 x.HeroObject != null &&
                 x.HeroObject.Clan != null &&
                 x.HeroObject != prisoner);

            if (prisoners != null && !prisoners.IsEmpty())
            {
                if (prisoners.Count() > index)
                {
                    return prisoners.ElementAt(index).HeroObject;
                }
            }
            return null;
        }

        bool _hero_can_accuse_prisoner_condition(Hero hero, Hero prisoner, int index)
        {
            Hero hero_accused = get_any_prisoner_to_be_blamed(hero, prisoner, index);
            if (hero_accused == null)
            {
                return false;
            }

            StringHelpers.SetCharacterProperties($"accuseD{index}", hero_accused.CharacterObject);
            return true;
        }


        private bool _hero_has_enougth_gold_for_reparation_condition()
        {
            int reparation = _get_reparation_value();
            MBTextManager.SetTextVariable("REPARATION", reparation);
            return this._targetHero.Gold >= reparation;
        }

        private bool _hero_reparation_condition()
        {
            MBTextManager.SetTextVariable("REPARATION", _get_reparation_value());
            return true;
        }

        private Hero _get_victim()
        {
            return this._targetHero != null ? this._targetHero : null;
        }

        private bool _hero_will_not_pay_reparation_on_clickable(Hero requester, Hero leader, out TextObject text)
        {

            bool party_let_revenge_con = _will_party_leader_let_the_criminal_die(requester, leader);
            text = TextObject.GetEmpty();

            if (party_let_revenge_con)
            {
                text = new TextObject("{=*}Certain death");
            }
            else
            {
                text = new TextObject("{=*}You are saved");
            }

            return true;
        }

        private bool _hero_will_not_pay_reparation_on_condition(Hero requester, Hero leader)
        {
            if (leader == null || requester == null)
                return false;

            bool party_let_revenge_con = _will_party_leader_let_the_criminal_die(requester, leader);

            if (party_let_revenge_con)
            {
                MBTextManager.SetTextVariable("PL_NOT_PAY_LEADER_ANSW",
                    new TextObject("{=PRev0063}Peasant will have your head.[if:convo_thinking][rf:convo_grave][ib:closed]"), false);
            }
            else
            {
                MBTextManager.SetTextVariable("PL_NOT_PAY_LEADER_ANSW",
                    new TextObject("{=PRev0064}You will be fine.[if:convo_happy][if:convo_thinking][ib:closed]"), false);
            }
            return true;
        }

        private bool _will_party_leader_let_the_criminal_die(Hero requester, Hero leader)//MBRandom.RandomInt(10) > 5; //TODO: Fix me
        {
            // bool party_relatives_with_criminal_condition = (currentRevenge.party.Owner.Children.Contains(currentRevenge.criminal.HeroObject)||
            //currentRevenge.criminal.HeroObject.Children.Contains(currentRevenge.party.Owner))&&
            //                                          CheckConditions(currentRevenge.party.Owner,currentRevenge.criminal.HeroObject,
            //                                          _cfg.values.ai.lordIfRelativesWillHelpTheCriminal);
            // bool party_help_criminal_con = CheckConditions(currentRevenge.party.Owner,
            //     currentRevenge.executioner.HeroObject,_cfg.values.ai.lordWillAffordToHelpTheCriminalEnemy);
            // bool party_friend_to_criminal_con = currentRevenge.party.Owner.IsFriend(currentRevenge.criminal.HeroObject);
            // bool party_overide_con = CheckConditions(currentRevenge.party.Owner,
            //     currentRevenge.executioner.HeroObject,_cfg.values.ai.partyLordLetNotableToKillTheCriminalEvenIfOtherConditionsDoNotLet)||
            //     currentRevenge.party.Owner.IsFriend(currentRevenge.executioner.HeroObject);
            // bool party_let_revenge_con = (!party_help_criminal_con&&!party_friend_to_criminal_con&&!party_relatives_with_criminal_condition)||party_overide_con;

            // return party_let_revenge_con;



            return leader.GetTraitLevel(DefaultTraits.Mercy) < 0;
        }

        private void _pay_reparation(Hero sender, Hero receiver)
        {
            GiveGoldAction.ApplyBetweenCharacters(sender, receiver, _get_reparation_value(), false);
        }

        private void ExecuteHero(Hero executioner, Hero victim)
        {
            if (victim != Hero.MainHero)
            {
                MBInformationManager.ShowSceneNotification(HeroExecutionSceneNotificationData.CreateForInformingPlayer(
                    executioner, victim, CampaignTime.Now, SceneNotificationData.RelevantContextType.Map));
                KillCharacterAction.ApplyByExecution(victim, executioner, true, true);
            }
            else
            {
                KillCharacterAction.ApplyByExecution(victim, executioner, true, false);
            }

        }

        private void _disband_revenger_party()
        {
            if (_revengerParty != null && _revengerHero != null)
            {
                if (_revengerParty.IsDisbanding == false)
                {
                    if (_revengerParty.MapEvent == null) // crash during battle update map event, if not checked
                    {
                        DestroyPartyAction.ApplyForDisbanding(_revengerParty, _revengerHero.HomeSettlement);
                    }
                }
                else
                {
                    log($"Cannot disband party of quest giver , because MapEvent is not null or party is already disbanding.");
                }
            }
            else
            {
                if (_revengerHero == null)
                {
                    log($"Revenger is null at _disband_revenger_party.");
                }

                if (_revengerParty == null)
                {
                    log($"Revenger party is null at _disband_revenger_party.");
                }
            }
        }

        private void CompleteQuestWithSuccessConsequences()
        {
            log("Completing quest with success consequences.");
            _disband_revenger_party();
            base.CompleteQuestWithSuccess();
        }

        private void CompleteQuestWithFailConsequences()
        {
            log("Completing quest with fail consequences.");
            _disband_revenger_party();
            base.CompleteQuestWithFail();
        }

        private void CompleteQuestWithCancelConsequences()
        {
            log("Completing quest with cancel consequences.");
            _disband_revenger_party();
            base.CompleteQuestWithCancel();
        }

        private void CompleteQuestWithBetrayConsequences()
        {
            log("Completing quest with betrayal consequences.");
            _disband_revenger_party();
            base.CompleteQuestWithBetrayal();
        }

        #region REPARATION BARTER
        private bool barter_successful_condition()
        {
            return Campaign.Current.BarterManager.LastBarterIsAccepted;
        }

        public bool InitializeReparationsBarterableBarterContext(Barterable barterable, BarterData args, object obj)
        {
            return barterable.GetType() == typeof(ReparationsBarterable) && barterable.OriginalOwner == Hero.OneToOneConversationHero;
        }

        private void _player_barter_consequence()
        {
            if (Hero.OneToOneConversationHero.PartyBelongedTo == null)
            {
                System.Diagnostics.Debug.WriteLine($"Cannot barter.");
                return; //Cannot use, when other party is null.
            }
            List<Barterable> barterables = new List<Barterable>();
            barterables.Add(new ReparationsBarterable(Hero.OneToOneConversationHero, PartyBase.MainParty, null, Hero.MainHero, _get_reparation_value()));
            BarterManager instance = BarterManager.Instance;
            instance.StartBarterOffer(
                Hero.MainHero,
                Hero.OneToOneConversationHero,
                PartyBase.MainParty,
                Hero.OneToOneConversationHero.PartyBelongedTo.Party, null,
                new BarterManager.BarterContextInitializer(InitializeReparationsBarterableBarterContext), 0, false, barterables);
        }
        #endregion

        #region quest_party

        private MobileParty CreateNotableRelativeParty(Hero RelativeSource)
        {
            if (_revengerHero == null)
            {
                _revengerHero = HeroCreator.CreateRelativeNotableHero(RelativeSource);
            }
            else if (_revengerHero.IsAlive == false)
            {
                log($"Revenger {_revengerHero.Name} is not alive. Cannot create revenger party.");
                return null;
            }

            int size = (int)RelativeSource.HomeSettlement.Village.Hearth >= _cfg.values.peasantRevengeMaxPartySize - 1 ?
            _cfg.values.peasantRevengeMaxPartySize - 1 :
            (int)RelativeSource.HomeSettlement.Village.Hearth;

            TextObject textObject = new TextObject($"{revengerPartyNameStart}{RelativeSource.Name}".Replace(' ', '_'), null);
            MobileParty mobileParty = MobileParty.CreateParty($"{revengerPartyNameStart}{RelativeSource.Name}".Replace(' ', '_'), null);
            CharacterObject villager = RelativeSource.Culture.Villager;
            TroopRoster troopRoster = new TroopRoster(mobileParty.Party);
            mobileParty.Party.SetCustomName(new TextObject(_cfg.values.revengerPartyName));
            mobileParty.Party.SetCustomOwner(_revengerHero);
            troopRoster.AddToCounts(_revengerHero.CharacterObject, 1, true, 0, 0, true, -1);
            troopRoster.AddToCounts(villager, size, false, 0, 0, true, -1);
            mobileParty.InitializeMobilePartyAtPosition(troopRoster, new TroopRoster(mobileParty.Party), _revengerHero.HomeSettlement.Position);
            mobileParty.InitializePartyTrade(size * 100);

            mobileParty.SetCustomHomeSettlement(_revengerHero.HomeSettlement);
            mobileParty.SetPartyUsedByQuest(true);
            mobileParty.ShouldJoinPlayerBattles = false;
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse"), size);
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("butter"), size * 2);
            mobileParty.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("cheese"), size * 2);
            //mobileParty.IgnoreForHours(_cfg.values.peasantRevengeTimeoutInDays*24f*10f); //if not ignored, ai can kill them and notable will respawn in the village
            mobileParty.Ai.SetDoNotMakeNewDecisions(true);
            mobileParty.Party.SetVisualAsDirty();

            mobileParty.Aggressiveness = 0f;
            return mobileParty;

        }

        private MobileParty CreateNotableAssistantParty(Hero QuestGiver)
        {
            string[] revenger_banners =
        {
            "31.116.145.1738.1518.768.788.1.0.0.113.116.116.390.335.771.811.0.1.0", /*chicken in the box*/
            "31.116.145.1738.1518.768.788.1.0.0.113.116.116.186.160.767.797.0.1.0.532.116.116.74.366.602.793.0.1.0.532.116.116.80.397.945.793.0.1.0", /*chicken in the box and two forks*/
            "31.116.145.1738.1518.768.788.1.0.0.124.116.116.186.160.767.797.0.1.0.532.116.116.74.366.602.793.0.1.0.532.116.116.80.397.945.793.0.1.0", /*horse in the box and two forks*/
            "31.116.145.1738.1518.768.788.1.0.0.149.116.116.186.160.767.797.0.0.0.532.116.116.74.366.602.793.0.1.0.532.116.116.80.397.945.793.0.1.0", /*boar in the box and two forks*/
            "31.116.145.1738.1518.768.788.1.0.0.505.116.116.186.160.767.881.0.0.0.308.116.116.257.215.779.708.0.0.155", /* cube nad fork*/
        };

            var production = QuestGiver.HomeSettlement.Village.VillageType.PrimaryProduction;
            int flag_symbol_index = 0;

            if (production.Name.ToString().ToLower().Contains("horse"))
            {
                flag_symbol_index = 2;
            }
            else if (production.Name.ToString().ToLower().Contains("salt"))
            {
                flag_symbol_index = 4;
            }
            else if (production.Name.ToString().ToLower().Contains("wool"))
            {
                flag_symbol_index = 2;
            }

            TextObject clanName = new TextObject($"{QuestGiver.Name}'s farm");
            CultureObject culture = QuestGiver.Culture;
            Settlement village_settlement = QuestGiver.HomeSettlement.Village.Settlement;

            _revengerClan = Clan.CreateClan(clanName.ToString());

            lock (_revengerClan)
            {
                _revengerClan.ChangeClanName(clanName, clanName);
                _revengerClan.Culture = culture;
                _revengerClan.Banner = new Banner(revenger_banners[flag_symbol_index]);
                _revengerClan.SetInitialHomeSettlement(village_settlement);
                _revengerClan.UpdateBannerColor(village_settlement.OwnerClan.Banner.GetPrimaryColor(), village_settlement.OwnerClan.Banner.GetSecondaryColor());
            }

            List<CharacterObject> list = new List<CharacterObject>();
            foreach (CharacterObject characterObject in CharacterObject.All)
            {
                if (characterObject.Occupation == Occupation.Lord &&
                    characterObject.Culture == culture &&
                    characterObject.IsFemale == false
                    && characterObject.IsTemplate)
                {
                    list.Add(characterObject);
                }
            }

            if (list.IsEmpty())
            {
                return null;
            }

            CharacterObject charactertemplate = list.GetRandomElement();

            if (charactertemplate == null)
            {
                return null;
            }

            _revengerHero = HeroCreator.CreateSpecialHero(
                charactertemplate,
                village_settlement,
                _revengerClan,
                village_settlement.OwnerClan,
                MBRandom.RandomInt(18, 60));

            _revengerHero.IsMinorFactionHero = false;
            _revengerHero.ChangeHeroGold(Convert.ToInt32(village_settlement.Village.Gold));

            CharacterObject villager = QuestGiver.CharacterObject.Culture.Villager;

            EquipmentHelper.AssignHeroEquipmentFromEquipment(_revengerHero, villager.Equipment);

            _revengerClan.SetLeader(_revengerHero);
            _revengerClan.ConsiderAndUpdateHomeSettlement();
            CampaignEventDispatcher.Instance.OnClanCreated(_revengerClan, isCompanion: false);

            int size = (int)village_settlement.Village.Hearth >= _cfg.values.peasantRevengeMaxPartySize - 1 ?
                _cfg.values.peasantRevengeMaxPartySize - 1 : (int)village_settlement.Village.Hearth;

            TroopRoster tr = TroopRoster.CreateDummyTroopRoster();
            tr.AddToCounts(_revengerHero.CharacterObject, 1, true, 0, 0, true, -1);
            tr.AddToCounts(villager, size, false, 0, 0, true, -1);

            var mp = CustomPartyComponent.CreateCustomPartyWithTroopRoster(
            village_settlement.Position,
             3.0f,
             village_settlement,
             new TextObject("{=PRev0085}Revenger", null),
             _revengerClan, tr, TroopRoster.CreateDummyTroopRoster(), _revengerHero/*, "sumpter_horse", "stripped_leather_harness", 5, true*/);

            mp.Party.MobileParty.ChangePartyLeader(_revengerHero); //Fixes bug where the party leader is not set correctly when creating a custom party with a troop roster.

            mp.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse"), size);
            mp.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("butter"), size);
            mp.ItemRoster.AddToCounts(MBObjectManager.Instance.GetObject<ItemObject>("cheese"), size);

            mp.Ai.DisableAi();
            mp.Ai.SetDoNotMakeNewDecisions(true);
            mp.SetMoveGoToSettlement(village_settlement, MobileParty.NavigationType.Default, false);
            _revengerHero.ChangeState(Hero.CharacterStates.Active);
            mp.Party.SetVisualAsDirty();

            return mp;
        }
        #endregion //quest_party

        private void AddHeroIntoRevengerIgnoreList(Hero hero)
        {
            if (string.IsNullOrEmpty(_prevFailRevengeCapturerHeroNames))
            {
                _prevFailRevengeCapturerHeroNames = hero.GetName().ToString();

                log($"Revenger failed the revenge with {hero.GetName()}.");
            }
            else
            {
                if (_prevFailRevengeCapturerHeroNames.Contains(hero.GetName().ToString()) == false)
                {
                    _prevFailRevengeCapturerHeroNames += hero.GetName().ToString() + ";";

                    log($"Revenger failed the revenge with {hero.GetName()}.");
                }
            }
        }
    }
}
