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

bool PreservesHealingAndRawActorEvidence() {
    cbtevent event = Combat(1001, 2002, 895, -3456);
    const ag source = Actor(1001, "Healer", 2, 27, 1, true);
    const ag target = Actor(2002, "Recipient", 4, 55, 2);

    const auto converted = Convert(event, &source, &target, "Healing Wave");

    return converted.has_value() &&
        converted->kind == ConvertedEventKind::Healing &&
        converted->source.agent == 1001 &&
        converted->target.agent == 2002 &&
        converted->amount == 3456 &&
        converted->skill_id == 895 &&
        converted->provider_time == 55'000 &&
        converted->source.profession == 2 &&
        converted->source.elite == 27 &&
        converted->source.team == 1 &&
        converted->source.instance == 11 &&
        converted->source.master_instance == 33 &&
        converted->target.profession == 4 &&
        converted->target.elite == 55 &&
        converted->target.team == 2 &&
        converted->target.instance == 22 &&
        converted->target.master_instance == 44;
}

bool PreservesBoonRecipientAndDuration() {
    cbtevent event = Combat(1001, 2002, 1187, 4'500);
    event.is_statechange = CBTS_BUFFAPPLY;
    const ag source = Actor(1001, "Boon source", 7, 70, 1);
    const ag target = Actor(2002, "Boon recipient", 2, 64, 1);

    const auto converted = Convert(event, &source, &target, "Quickness");

    return converted.has_value() &&
        converted->kind == ConvertedEventKind::Boon &&
        converted->source.agent == 1001 &&
        converted->target.agent == 2002 &&
        converted->duration_milliseconds == 4'500 &&
        converted->amount == 0;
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

bool PreservesDocumentedAgentCallbackEvidence() {
    const ag source = Actor(1001, "Semimira", 0, 0, 7);
    const ag metadata = Actor(51, "Account.1234", 4, 55, 3, true);

    const auto converted = ConvertAgent(&source, &metadata);

    return converted.has_value() &&
        converted->source.agent == 1001 &&
        std::string_view(converted->source.name.data()) == "Semimira" &&
        converted->source.profession == 4 &&
        converted->source.elite == 55 &&
        converted->source.team == 7 &&
        converted->source.instance == 51 &&
        converted->source.self;
}

} // namespace

int main() {
    if (!PreservesHealingAndRawActorEvidence())
        return Fail("Healing conversion must preserve source, recipient, amount, and raw actor evidence.");
    if (!PreservesBoonRecipientAndDuration())
        return Fail("Boon conversion must preserve its recipient and applied duration.");
    if (!SkillIdAloneNeverCreatesHealing())
        return Fail("A skill id or name alone must never classify an event as healing.");
    if (!MapsOnlySupportedStateChanges())
        return Fail("Only explicitly supported state changes may become context events.");
    if (!PreservesDocumentedAgentCallbackEvidence())
        return Fail("Agent conversion must preserve documented callback metadata.");
    return 0;
}
