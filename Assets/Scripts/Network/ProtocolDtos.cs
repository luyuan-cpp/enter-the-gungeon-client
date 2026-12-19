using System;

namespace LingChong.Network
{
    // Flat JsonUtility-compatible DTOs matching server-platform/game-ext and server-battle.

    [Serializable]
    public sealed class LoginResponseDto
    {
        public bool ok;
        public string account_id;
        public string nickname;
        public string platform;
        public string equipped_skin_id;
        public string equipped_pet_id;
        public string[] owned_skus;
        public bool ad_free_permanent;
        public int journal_exp;
        public string error;
    }

    [Serializable]
    public sealed class SkuDto
    {
        public string id;
        public string name;
        public string category;
        public string tier;
        public int price_cents;
        public int combat_bonus; // Always 0
        public bool trial_eligible;
        public bool host_shared;
        public string preview_art_path;
    }

    [Serializable]
    public sealed class BundleDefDto
    {
        public string id;
        public string name;
        public string[] item_sku_ids;
        public int discount_percent;
        public string preview_art_path;
    }

    [Serializable]
    public sealed class ShopCatalogResponseDto
    {
        public bool ok;
        public string platform;
        public bool real_money_hidden;
        public bool ad_reward_enabled;
        public SkuDto[] skus;
        public BundleDefDto[] bundles;
    }

    [Serializable]
    public sealed class BundleQuoteResponseDto
    {
        public bool ok;
        public string quote_id;
        public string bundle_id;
        public string[] missing_sku_ids;
        public int owned_count;
        public int original_cents;
        public int final_price_cents;
        public long expires_at;
        public string error;
    }

    [Serializable]
    public sealed class JournalVolumeDto
    {
        public string id;
        public string title;
        public string premium_sku_id;
        public int max_level;
        public int exp_per_level;
        public bool never_expires;
        public string preview_art_path;
    }

    [Serializable]
    public sealed class JournalStateResponseDto
    {
        public bool ok;
        public string active_volume_id;
        public int journal_exp;
        public int level;
        public bool never_expires;
        public JournalVolumeDto[] volumes;
        public string[] unlocked_premium_volumes;
        public string[] claimed_keys;
        public string error;
    }

    [Serializable]
    public sealed class RoomSummaryDto
    {
        public string room_id;
        public string host_id;
        public int player_count;
        public int max_players;
        public int wave;
        public int max_waves;
        public string status;
        public string template_code;
        public string theme_id;
    }

    [Serializable]
    public sealed class RoomListResponseDto
    {
        public bool ok;
        public RoomSummaryDto[] rooms;
    }

    [Serializable]
    public sealed class QuickMatchResponseDto
    {
        public bool ok;
        public string room_id;
        public bool joined_open;
        public int player_count;
        public int max_players;
        public string template_code;
        public string ticket;
        public string error;
    }

    [Serializable]
    public sealed class JoinTicketResponseDto
    {
        public bool ok;
        public string room_id;
        public string ticket;
        public string error;
    }

    [Serializable]
    public sealed class GenericOkDto
    {
        public bool ok;
        public string error;
        public string code;
        public int reward_coins;
        public int weekly_remaining;
        public bool skipped_via_ad_free;
        public float reward_cap_ratio;
    }

    [Serializable]
    public sealed class CloudSaveSlotDto
    {
        public string slot_key;
        public string payload_json;
        public long saved_at;
    }

    [Serializable]
    public sealed class CloudLoadResponseDto
    {
        public bool ok;
        public CloudSaveSlotDto save;
        public string error;
    }

    [Serializable]
    public sealed class ClientInputDto
    {
        public string type; // "input" | "ping" | "switch_weapon" | "shop_buy" | "shop_reroll" | "shop_seal" | "shop_skip" | "use_altar" | "use_blank" | "flip_table" | "open_chest" | "select_hero" | "next_room" | "auto_aim"
        public long seq;
        public float move_x;
        public float move_y;
        public float aim_x;
        public float aim_y;
        public bool fire;
        public bool dodge_roll;
        public bool rescue;
        public int weapon_index;
        public string shop_item_id;
        public string seal_relic_id;
        public string hero_id;
        public bool auto_aim;
    }

    [Serializable]
    public sealed class PlayerViewDto
    {
        public string account_id;
        public string nickname;
        public float x;
        public float y;
        public float facing_x;
        public float facing_y;
        public float hp;
        public float max_hp;
        public float shield;
        public string weapon_id;
        public string weapon_name;
        public int weapon_tier;
        public string element;
        public bool rolling;
        public bool invulnerable;
        public float roll_cooldown_ratio;
        public bool downed;
        public string rescuing_id;
        public float rescue_progress;
        public bool connected;
        public bool auto_aim;
        public string hero_id;
        public string skin_id;
        public string pet_id;
        public int blanks;
        public int keys;
        public string active_synergy;
        public float shop_discount;
        public string[] relics;
        public int kills;
        public int coins;
    }

    [Serializable]
    public sealed class EnemyViewDto
    {
        public string id;
        public string archetype;
        public string name;
        public bool is_boss;
        public int boss_phase;
        public float x;
        public float y;
        public float hp;
        public float max_hp;
        public string state;
        public bool exposed;
        public string element_mark;
        public string focus_target_id;
    }

    [Serializable]
    public sealed class BulletViewDto
    {
        public string id;
        public string owner_type;
        public string owner_id;
        public string element;
        public float x;
        public float y;
        public float vx;
        public float vy;
    }

    [Serializable]
    public sealed class PropViewDto
    {
        public string id;
        public string kind;
        public float x;
        public float y;
        public float radius;
        public float hp;
        public float max_hp;
        public bool active;
    }

    [Serializable]
    public sealed class ShopOfferDto
    {
        public string id;
        public string name;
        public string kind;
        public int cost;
        public string desc;
        public bool sold;
    }

    [Serializable]
    public sealed class CombatEventDto
    {
        public long id;
        public string kind;
        public float x;
        public float y;
        public string text;
        public int value;
    }

    [Serializable]
    public sealed class RoomSnapshotDto
    {
        public string type;
        public string room_id;
        public string room_name;
        public string floor_bg_key;
        public string template_code;
        public long tick;
        public int wave;
        public int max_waves;
        public string status;
        public string phase;
        public bool portal_open;
        public float intermission_left;
        public int fever_combo;
        public bool fever_active;
        public int synergy_count;
        public string macro_directive;
        public string macro_source;
        public string macro_callout;
        public PlayerViewDto[] players;
        public EnemyViewDto[] enemies;
        public BulletViewDto[] bullets;
        public PropViewDto[] props;
        public ShopOfferDto[] shop_offers;
        public CombatEventDto[] events;
    }
}
