# QuestShade preset server

The public preset browser (Effects > Preset browser in the mod). A Cloudflare Worker with a D1 database, free tier.

Deploy (once):

    npx wrangler login
    npx wrangler d1 create questshade-presets      # paste the database_id into wrangler.toml
    npx wrangler d1 execute questshade-presets --remote --file=schema.sql
    npx wrangler secret put ADMIN_KEY              # any long random string, for hiding presets
    npx wrangler secret put DISCORD_WEBHOOK        # optional: a #mod-log webhook, new shares + reports
    npx wrangler deploy

Ban menu: Ctrl+F1 on the website (or `/#admin` on a phone). It finds people by the names they use or used (Meta username, GoPro overlay, preset maker) and bans one player or a name, see `src/bans.js`.
The password is chosen with a one-time link: `node setup-code.mjs` prints a new one (it works once, for 48 hours). A new password signs everybody out.

Hide a preset: `curl -X DELETE -H "Authorization: Bearer ADMIN_KEY" https://<worker>/api/presets/<id>`
Un-hide: `curl -X POST -H "Authorization: Bearer ADMIN_KEY" https://<worker>/api/presets/<id>/restore`
