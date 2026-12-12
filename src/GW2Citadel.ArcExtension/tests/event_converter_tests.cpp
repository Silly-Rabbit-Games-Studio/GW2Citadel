#include <iostream>
#include <string_view>

#include "event_converter.h"

namespace {

int Fail(const char* message) {
    std::cerr << message << '\n';
    return 1;
}

ag Actor(
    std::uintptr_t id,
    const char* name,
    std::uint32_t profession,
    std::uint32_t elite,
    std::uint16_t team,
    bool self = false) {
    return ag{name, id, profession, elite, self ? 1u : 0u, team};
}

cbtevent Combat(
    std::uint64_t source,
    std::uint64_t target,
    std::uint32_t skill,
    std::int32_t amount) {
    cbtevent event{};
    event.time = 55'000;
    event.src_agent = source;
    event.dst_agent = target;
    event.skillid = skill;
    event.value = amount;
    event.src_instid = 11;
    event.dst_instid = 22;
    event.src_master_instid = 33;
    event.dst_master_instid = 44;
    event.is_statechange = CBTS_COMBAT;
    return event;
}

bool NegativeAmountsRemainUnsupported() {
    cbtevent direct = Combat(1001, 2002, 895, -3456);
    cbtevent buff = Combat(1001, 2002, 895, 0);
    buff.buff = 1;
    buff.buff_dmg = -3456;

    return !Convert(direct, nullptr, nullptr, "Healing Wave").has_value() &&
        !Convert(buff, nullptr, nullptr, "Regeneration").has_value();
}

bool PreservesBoonRecipientAndDuration() {
    cbtevent event = Combat(1001, 2002, 1187, 4'500);
    event.is_statechange = CBTS_BUFFAPPLY;
    const ag source = Actor(1001, "Boon source", 7, 70, 1);
    const ag target = Actor(2002, "Boon recipient", 2, 64, 1);

    const auto converted = Convert(event, &source, &target, "Quickness");

    return converted.has_value() &&
        converted->kind == ConvertedEventKind::Boon &&
        converted->source.event_agent == 1001 &&
        converted->target.event_agent == 2002 &&
        converted->duration_milliseconds == 4'500 &&
        converted->amount == 0;
}

bool RemovalIsABoonRemoveNotDamage(const cbtevent& removal, const ag& source, const ag& target) {
    const auto removed = Convert(removal, &source, &target, "Quickness");
    cbtevent manual = removal;
    manual.is_buffremove = 3;
    return removed.has_value() && removed->kind == ConvertedEventKind::BoonRemove &&
        removed->amount == 1 && removed->duration_milliseconds == 5'000 &&
        !Convert(manual, &source, &target, "Quickness").has_value();
}

bool LiveBoonApplicationIsABoonNotDamage() {
    const ag source = Actor(1001, "Firebrand", 1, 62, 1, true);
    const ag target = Actor(2002, "Squadmate", 2, 0, 1);
    cbtevent apply = Combat(1001, 2002, 1187, 5'000);
    apply.buff = 1;
    apply.overstack_value = 1'000;
    cbtevent removal = Combat(1001, 2002, 1187, 5'000);
    removal.buff = 1;
    removal.buff_dmg = 5'000;
    removal.is_buffremove = 1;
    cbtevent wasted = apply;
    wasted.overstack_value = 5'000;

    const auto boon = Convert(apply, &source, &target, "Quickness");
    return boon.has_value() && boon->kind == ConvertedEventKind::Boon &&
        boon->duration_milliseconds == 4'000 &&
        boon->source.event_agent == 1001 && boon->target.event_agent == 2002 &&
        RemovalIsABoonRemoveNotDamage(removal, source, target) &&
        !Convert(wasted, &source, &target, "Quickness").has_value();
}

bool SkillIdAloneNeverCreatesHealing() {
    cbtevent event = Combat(1001, 2002, 895, 3456);
    const auto converted = Convert(event, nullptr, nullptr, "Healing Wave");
    return converted.has_value() &&
        converted->kind == ConvertedEventKind::Damage &&
        converted->amount == 3456;
}

bool MapsOnlySupportedStateChanges() {
    cbtevent enter = Combat(1001, 0, 0, 0);
    enter.is_statechange = CBTS_ENTERCOMBAT;
    cbtevent exit = enter;
    exit.is_statechange = CBTS_EXITCOMBAT;
    cbtevent unsupported = enter;
    unsupported.is_statechange = 63;

    const auto entered = Convert(enter, nullptr, nullptr, nullptr);
    const auto exited = Convert(exit, nullptr, nullptr, nullptr);
    return entered.has_value() &&
        entered->kind == ConvertedEventKind::Context &&
        entered->context == ContextKind::EnterCombat &&
        entered->state_change == CBTS_ENTERCOMBAT &&
        exited.has_value() &&
        exited->context == ContextKind::ExitCombat &&
        !Convert(unsupported, nullptr, nullptr, nullptr).has_value();
}

bool SquadCombatEndIsDistinctFromPerAgentExit() {
    cbtevent exit = Combat(1001, 3, 0, 0);
    exit.is_statechange = CBTS_EXITCOMBAT;
    cbtevent squad_end{};
    squad_end.time = 56'000;
    squad_end.is_statechange = CBTS_SQCOMBATEND;

    const auto exited = Convert(exit, nullptr, nullptr, nullptr, 20, 1);
    const auto ended = Convert(squad_end, nullptr, nullptr, nullptr, 21, 1);

    return exited.has_value() &&
        exited->context == ContextKind::ExitCombat &&
        ended.has_value() &&
        ended->context == ContextKind::SquadCombatEnd;
}

bool PreservesCallbackOrderingEvidenceAndRejectsUnknownRevision() {
    cbtevent event = Combat(1001, 2002, 1234, 500);
    const auto converted = Convert(event, nullptr, nullptr, "Strike", 42, 1);

    return converted.has_value() &&
        converted->callback_id == 42 &&
        converted->callback_revision == 1 &&
        !Convert(event, nullptr, nullptr, "Strike", 43, 2).has_value();
}

bool AgentAdditionPreservesAccountAndSubgroupEvidence() {
    const ag source = Actor(1001, "Semimira", 1, 0, 7);
    const ag metadata = Actor(51, ":Account.1234", 4, 55, 3, true);

    const auto converted = ConvertAgent(&source, &metadata);

    return converted.has_value() &&
        converted->agent_change == AgentChangeKind::Addition &&
        converted->source.event_agent == 0 &&
        converted->source.callback_agent == 1001 &&
        std::string_view(converted->source.name.data()) == "Semimira" &&
        std::string_view(converted->source.account_name.data()) == ":Account.1234" &&
        converted->source.profession == 4 &&
        converted->source.elite == 55 &&
        converted->source.team == 7 &&
        converted->source.subgroup == 3 &&
        converted->source.instance == 51 &&
        converted->source.self;
}

bool AgentRemovalIsNotTreatedAsAddition() {
    const ag removed = Actor(1001, "Semimira", 0, 0, 7);
    const auto converted = ConvertAgent(&removed, nullptr);
    return converted.has_value() &&
        converted->agent_change == AgentChangeKind::Removal &&
        converted->source.callback_agent == 1001 &&
        converted->source.profession == 0 &&
        converted->source.instance == 0;
}

bool TargetChangeIsNotTreatedAsAgentMembership() {
    const ag target = Actor(2002, "Target", 0, 1, 0);
    const auto converted = ConvertAgent(&target, nullptr);
    return converted.has_value() &&
        converted->agent_change == AgentChangeKind::TargetChange &&
        converted->source.callback_agent == 2002;
}

bool IsEmptyActorEvidence(const ActorEvidence& actor) {
    return actor.event_agent == 0 &&
        actor.callback_agent == 0 &&
        actor.profession == 0 &&
        actor.elite == 0 &&
        actor.team == 0 &&
        actor.subgroup == 0 &&
        actor.instance == 0 &&
        actor.master_instance == 0 &&
        !actor.self &&
        actor.name[0] == '\0' &&
        actor.account_name[0] == '\0';
}

bool EnterAndExitPreserveOverloadedContextFields() {
    cbtevent enter = Combat(1001, 3, 0, 4);
    enter.buff_dmg = 55;
    enter.dst_instid = 77;
    enter.dst_master_instid = 88;
    enter.is_statechange = CBTS_ENTERCOMBAT;
    const ag source = Actor(9001, "Semimira", 0, 0, 7, true);
    const ag misleading_target = Actor(9002, "Not a target", 8, 99, 6, true);
    const auto entered = Convert(enter, &source, &misleading_target, nullptr);

    cbtevent exit = enter;
    exit.is_statechange = CBTS_EXITCOMBAT;
    const auto exited = Convert(exit, &source, &misleading_target, nullptr);

    return entered.has_value() &&
        entered->context == ContextKind::EnterCombat &&
        entered->context_subgroup == 3 &&
        entered->source.event_agent == 1001 &&
        entered->source.callback_agent == 9001 &&
        entered->source.profession == 4 &&
        entered->source.elite == 55 &&
        IsEmptyActorEvidence(entered->target) &&
        exited.has_value() &&
        exited->context == ContextKind::ExitCombat &&
        exited->context_subgroup == 3 &&
        IsEmptyActorEvidence(exited->target);
}

bool ConflictingEventAndCallbackAgentIdsRemainAuditable() {
    cbtevent event = Combat(1001, 2002, 1234, 500);
    const ag source = Actor(9001, "Source", 2, 27, 1);
    const ag target = Actor(9002, "Target", 4, 55, 2);
    const auto converted = Convert(event, &source, &target, "Strike");

    return converted.has_value() &&
        converted->source.event_agent == 1001 &&
        converted->source.callback_agent == 9001 &&
        converted->target.event_agent == 2002 &&
        converted->target.callback_agent == 9002;
}

bool LocalHealingByThePlayerIsConverted() {
    const ag self = Actor(1001, "Me", 3, 0, 1, true);
    const ag ally = Actor(2002, "Ally", 2, 0, 1);
    cbtevent direct = Combat(1001, 2002, 5503, 2400);
    cbtevent overTime = Combat(1001, 2002, 718, 0);
    overTime.buff = 1;
    overTime.buff_dmg = 310;

    const auto a = ConvertLocalHealing(direct, &self, &ally, "Healing Spring");
    const auto b = ConvertLocalHealing(overTime, &self, &ally, "Regeneration");
    return a.has_value() && a->kind == ConvertedEventKind::Healing && a->amount == 2400 &&
        a->callback_id == 0 && std::string_view(a->skill_name.data()) == "Healing Spring" &&
        b.has_value() && b->kind == ConvertedEventKind::Healing && b->amount == 310;
}

bool LocalHealingReceivedFromASquadmateIsConverted() {
    const ag self = Actor(1001, "Me", 3, 0, 1, true);
    const ag healer = Actor(3003, "Squad healer", 2, 0, 1);
    const auto heal = ConvertLocalHealing(Combat(3003, 1001, 5503, 900), &healer, &self, "Healing Spring");
    return heal.has_value() && heal->kind == ConvertedEventKind::Healing && heal->amount == 900 &&
        heal->source.event_agent == 3003 && heal->target.event_agent == 1001;
}

bool LocalHealingIgnoresDamageBarrierOthersAndNonStrikes() {
    const ag self = Actor(1001, "Me", 3, 0, 1, true);
    const ag other = Actor(3003, "Someone else", 2, 0, 1);
    cbtevent damage = Combat(1001, 2002, 5503, -900);
    cbtevent barrier = Combat(1001, 2002, 5503, 900);
    barrier.is_shields = 1;
    const ag ally = Actor(2002, "Ally", 2, 0, 1);
    cbtevent betweenOthers = Combat(3003, 2002, 5503, 900);
    cbtevent blocked = Combat(1001, 2002, 5503, 900);
    blocked.result = 3;
    cbtevent removal = Combat(1001, 2002, 5503, 900);
    removal.is_buffremove = 1;
    return !ConvertLocalHealing(damage, &self, nullptr, "x").has_value() &&
        !ConvertLocalHealing(barrier, &self, nullptr, "x").has_value() &&
        !ConvertLocalHealing(betweenOthers, &other, &ally, "x").has_value() &&
        !ConvertLocalHealing(betweenOthers, &other, nullptr, "x").has_value() &&
        !ConvertLocalHealing(blocked, &self, nullptr, "x").has_value() &&
        !ConvertLocalHealing(removal, &self, nullptr, "x").has_value() &&
        !ConvertLocalHealing(Combat(1001, 2002, 5503, 900), nullptr, nullptr, "x").has_value();
}

} // namespace

int main() {
    if (!LocalHealingByThePlayerIsConverted())
        return Fail("Local-callback healing by the player must become Healing events.");
    if (!LocalHealingReceivedFromASquadmateIsConverted())
        return Fail("Heals the player receives from squadmates must become Healing events.");
    if (!LocalHealingIgnoresDamageBarrierOthersAndNonStrikes())
        return Fail("Local healing conversion must ignore damage, barrier, heals between other players and non-strike results.");
    if (!NegativeAmountsRemainUnsupported())
        return Fail("Negative callback amounts must remain unsupported rather than inferred as healing.");
    if (!PreservesBoonRecipientAndDuration())
        return Fail("Boon conversion must preserve its recipient and applied duration.");
    if (!LiveBoonApplicationIsABoonNotDamage())
        return Fail("Live buff applications must become Boon events (minus overstack), and removals must be ignored.");
    if (!SkillIdAloneNeverCreatesHealing())
        return Fail("A skill id or name alone must never classify an event as healing.");
    if (!MapsOnlySupportedStateChanges())
        return Fail("Only explicitly supported state changes may become context events.");
    if (!SquadCombatEndIsDistinctFromPerAgentExit())
        return Fail("Per-agent ExitCombat must remain context while SquadCombatEnd is the shared reset boundary.");
    if (!PreservesCallbackOrderingEvidenceAndRejectsUnknownRevision())
        return Fail("Callback id/revision must survive conversion and unknown revisions must fail closed.");
    if (!AgentAdditionPreservesAccountAndSubgroupEvidence())
        return Fail("Agent additions must preserve account and subgroup evidence from dst.");
    if (!AgentRemovalIsNotTreatedAsAddition())
        return Fail("Agent removals must be distinct from additions.");
    if (!TargetChangeIsNotTreatedAsAgentMembership())
        return Fail("Target changes must be distinct from agent membership changes.");
    if (!EnterAndExitPreserveOverloadedContextFields())
        return Fail("Enter/exit context must preserve subgroup, profession, and elite overloads.");
    if (!ConflictingEventAndCallbackAgentIdsRemainAuditable())
        return Fail("Event agent IDs and callback ag.id associations must remain distinct.");
    return 0;
}
