// A stunt that moves another player's hero asks that player first. Six seconds to answer; silence is a no.
using System;
using System.Threading.Tasks;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    public static class AllyConsent
    {
        public const long AnswerMs = 6000;

        public static Task Respond(ITableTransport db, ConsentPrompt prompt, bool allow) =>
            db.Set("consentReplies/" + db.Uid, new ConsentReply { id = prompt.id, allow = allow });

        /// <summary>Null when the stunt may go ahead, or why it may not.</summary>
        public static async Task<string> Ask(ITableTransport db, PermissionContext ctx, string uid, string id, In.ResolveStunt q)
        {
            if (string.IsNullOrEmpty(q.allyId) || q.allyId == q.actor) return null;
            var seat = Protocol.OwnerOf(ctx, q.allyId);
            var owner = seat == Protocol.Shared ? ctx.meta.hostUid : seat;
            if (owner == uid) return null;
            var pref = ctx.meta.prefs?.allyConsentDefault ?? "ask";
            if (pref == "allow") return null;
            if (pref == "deny") return "Ally declined (Session Zero: Deny ally stunts)";

            var path = "consent/" + owner;
            var reply = "consentReplies/" + owner;
            var prompt = q.prompt ?? "";
            var ask = new ConsentPrompt
            {
                id = id, fromHero = q.actor, allyId = q.allyId, summary = prompt.Length > 160 ? prompt.Substring(0, 160) : prompt, expiresAt = db.Now + AnswerMs,
            };
            await db.Remove(reply);
            await db.Set(path, ask);
            var answered = new TaskCompletionSource<string>();
            var timer = db.Schedule(Math.Max(0, ask.expiresAt - db.Now), () => answered.TrySetResult("Ally consent timed out"));
            var watch = db.OnValue(reply, v =>
            {
                var r = v.As<ConsentReply>();
                if (r != null && r.id == id && db.Now < ask.expiresAt) answered.TrySetResult(r.allow ? null : "Ally declined");
            });
            try
            {
                var result = await answered.Task;
                if (result != null) await db.Set("notices/" + owner + "/ally", new Notice { intentId = id, reason = result, at = db.Now });
                return result;
            }
            finally
            {
                timer.Dispose();
                watch.Dispose();
                await db.Remove(path);
                await db.Remove(reply);
            }
        }
    }
}
