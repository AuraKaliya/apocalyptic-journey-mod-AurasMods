using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage
{
    internal static class LegacyMediaMigrations
    {
        private static readonly Lazy<XElement> Defaults = new Lazy<XElement>(() =>
        {
            using var bytes = typeof(LegacyMediaMigrations).Assembly.GetManifestResourceStream("AuraTools.Storage.MediaDefaults.json")
                ?? throw new InvalidDataException("Missing media migration defaults.");
            using var reader = new StreamReader(bytes);
            return LegacySettings.Read(reader.ReadToEnd());
        });

        internal static Result<Unit> Register(ISystemFileApi files)
        {
            foreach (var format in new[] { ("SkinSettings", 5), ("AudioSettings", 7), ("SkillCgSettings", 10), ("AuraToolsSettings", 2) })
            {
                for (int source = 1; source < format.Item2; source++)
                {
                    var result = files.RegisterDataMigration(format.Item1, source, format.Item2,
                        "AuraTools.Media." + format.Item1 + "." + source, json => ConvertDocument(format.Item1, format.Item2, json));
                    if (!result.IsSuccess) return result;
                }
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private static Result<string> ConvertDocument(string kind, int version, string json)
        {
            var body = LegacySettings.Read(json);
            var template = Defaults.Value.Element(kind);
            switch (kind)
            {
                case "SkinSettings": UpgradeSkin(body); break;
                case "AudioSettings": UpgradeAudio(body); break;
                case "SkillCgSettings": UpgradeCg(body, template!); break;
            }
            if (template != null) FillAbsent(body, template);
            Put(body, "schemaVersion", "number", version.ToString(CultureInfo.InvariantCulture));
            return Result<string>.Success(LegacySettings.Write(body));
        }

        // Only named settings are filled. Player-defined map keys and third-party fields survive round trips.
        private static void FillAbsent(XElement target, XElement defaults)
        {
            foreach (var part in defaults.Elements())
            {
                var existing = target.Element(part.Name);
                if (existing == null) target.Add(new XElement(part));
                else if (TypeOf(existing) != TypeOf(part)) throw new InvalidDataException("Invalid type for " + Key(part));
                else if (TypeOf(part) == "object") FillAbsent(existing, part);
            }
        }

        private static string TypeOf(XElement value) => (string?)value.Attribute("type") ?? "string";
        private static string Key(XElement value) => (string?)value.Attribute("item") ?? value.Name.LocalName;
        private static readonly XNamespace JsonNames = "item";

        private static XElement Property(string name, string type, object? contents = null)
        {
            try { XmlConvert.VerifyNCName(name); return new XElement(name, new XAttribute("type", type), contents); }
            catch (XmlException) { return new XElement(JsonNames + "item", new XAttribute("item", name), new XAttribute("type", type), contents); }
        }

        private static void Put(XElement parent, string name, string type, object? contents)
        {
            var property = Property(name, type, contents);
            var previous = parent.Elements().FirstOrDefault(p => Key(p).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (previous == null) parent.Add(property);
            else previous.ReplaceWith(property);
        }

        private static XElement Section(XElement parent, string name, string type = "object")
        {
            var child = parent.Element(name);
            if (child == null) { child = Property(name, type); parent.Add(child); }
            if (TypeOf(child) != type) throw new InvalidDataException("Invalid " + name + ", expected " + type);
            return child;
        }

        private static void RemapKeys(XElement? map, Func<string, string> translate)
        {
            if (map == null) return;
            if (TypeOf(map) != "object") throw new InvalidDataException("Invalid resource map " + Key(map));
            var normalized = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in map.Elements())
            {
                var key = translate(Key(member).Trim());
                if (key.Length != 0) normalized[key] = Property(key, TypeOf(member), member.Nodes());
            }
            map.ReplaceNodes(normalized.Values);
        }

        private static string SkinId(string value)
        {
            foreach (var known in new[] { "Terrias_wuna_wuna.summer_cool", "Terrias_columbina_columbina.restore_colors" })
            {
                string role = known.Substring(0, known.IndexOf('.'));
                if (value.Equals("Terrias:" + role + ":Terrias." + known, StringComparison.OrdinalIgnoreCase))
                    return "AuraToolsExp:" + role + ":AuraToolsExp." + known;
            }
            return value;
        }
        private static void UpgradeSkin(XElement body)
        {
            var ids = Section(body, "enabledSkinIds", "array");
            var normalized = ids.Elements().Select(item => TypeOf(item) == "string" ? SkinId(item.Value.Trim()) :
                throw new InvalidDataException("Invalid skin identity.")).Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            ids.ReplaceNodes(normalized.Select(id => Property("item", "string", id)));
            RemapKeys(body.Element("resourceOverrides"), SkinId);
            // Old allowlists also affect absent candidates. Preserve the original flag until the content catalog is available.
        }

        private static string VoiceId(string id)
        {
            foreach (var prefix in new[] { "AuraToolsExp:AuraToolsExp.Terrias.", "AuraToolsExp.Terrias." })
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "Terrias:Terrias." + id.Substring(prefix.Length);
            return id;
        }
        private static void UpgradeAudio(XElement body)
        {
            var bindings = body.Element("voice")?.Element("bindings");
            RemapKeys(bindings, VoiceId);
            if (bindings == null) return;
            foreach (var binding in bindings.Elements())
            {
                if (TypeOf(binding) != "object") throw new InvalidDataException("Invalid voice binding " + Key(binding));
                var provider = binding.Element("providerId");
                Put(binding, "providerId", "string", VoiceId(string.IsNullOrWhiteSpace(provider?.Value) ? Key(binding) : provider!.Value.Trim()));
                var resource = binding.Element("resourcePath");
                if (resource != null) resource.Value = resource.Value.Trim().Replace("/Voice/AuraToolsExp/", "/Voice/Terrias/");
            }
        }

        private static void UpgradeCg(XElement body, XElement template)
        {
            var card = body.Element("cardUseCg");
            static string CardCgId(string id) => id.Equals("AuraToolsExp:terrias.blazing-crown-collapse", StringComparison.OrdinalIgnoreCase)
                ? "Terrias:terrias.blazing-crown-collapse" : id;
            RemapKeys(card?.Element("registeredEntries"), CardCgId);
            RemapKeys(card?.Element("presentationOverrides"), CardCgId);
            var eventCg = body.Element("eventCg");
            if (eventCg != null)
            {
                if (eventCg.Element("scenes") == null) UpgradeEventScenes(eventCg, template.Element("eventCg")!);
                Put(eventCg, "schemaVersion", "number", "3");
            }
            if (body.Element("roles") is XElement roles && !Flag(body, "legacyRoleRulesMigrated", false))
            {
                if (TypeOf(roles) != "object") throw new InvalidDataException("Invalid legacy CG roles.");
                foreach (var role in roles.Elements()) UpgradeRole(body, role, template.Element("defaultPresentation")!);
                roles.Remove();
            }
            Put(body, "legacyRoleRulesMigrated", "boolean", "true");
        }

        private static void UpgradeEventScenes(XElement settings, XElement defaults)
        {
            var scenes = new XElement(defaults.Element("scenes")!);
            foreach (var scene in scenes.Elements())
            {
                var id = Key(scene);
                string flag = id.StartsWith("victory.", StringComparison.Ordinal) ? "specialVictoryEnabled" :
                    id == "battle-opening" ? "specialOpeningEnabled" : id == "battle-defeat" ? "battleDefeatEnabled" : "adventureSettlementEnabled";
                Put(scene, "enabled", "boolean", Flag(settings, flag, true) ? "true" : "false");
                foreach (var key in new[] { "backgroundResource", "baseWidth", "baseHeight", "fadeIn", "hold", "fadeOut" })
                    if (settings.Element(key) is XElement old) Put(scene, key, TypeOf(old), old.Nodes());
                if (id == "battle-opening" && settings.Element("specialBattleIds") is XElement battles)
                    Put(scene, "battleIds", "array", battles.Elements());
            }
            settings.Add(scenes);
        }

        private static bool Flag(XElement element, string name, bool fallback = true)
        {
            var value = element.Element(name);
            if (value == null) return fallback;
            if (TypeOf(value) == "boolean" && bool.TryParse(value.Value, out var flag)) return flag;
            throw new InvalidDataException("Invalid boolean " + name);
        }

        private static void UpgradeRole(XElement body, XElement role, XElement defaults)
        {
            string roleId = ((string?)role.Element("roleId") ?? Key(role)).Trim();
            if (roleId != "*") roleId = roleId.TrimStart('*');
            if (roleId.Length > 0 && roleId.All(c => c >= '0' && c <= '9')) roleId = "career_" + roleId;
            var rules = Section(role, "rules", "array").Elements().Where(rule =>
                !new[] { "PassiveEvent", "PassiveSkill" }.Contains((string?)rule.Element("triggerType"), StringComparer.OrdinalIgnoreCase)).ToArray();
            for (int i = 0; i < rules.Length; i++)
            {
                var rule = rules[i];
                var skill = ((string?)rule.Element("cardId") ?? "*").Trim();
                if (skill.Length == 0) skill = "*";
                string context = "skill|" + roleId.ToLowerInvariant() + "|" + skill.ToLowerInvariant();
                var visual = new XElement(defaults);
                foreach (var layer in new[] { body.Element("defaultPresentation"), role.Element("defaultPresentation"), rule, rule.Element("presentation") })
                    if (layer != null) OverlayPresentation(visual, layer, ReferenceEquals(layer, rule));
                string owner = ((string?)rule.Element("sourceOwnerModId") ?? "").Trim();
                string source = ((string?)rule.Element("sourceCgId") ?? "").Trim();
                string selection;
                if (owner.Length != 0 && source.Length != 0)
                {
                    if (owner.Equals("AuraToolsExp", StringComparison.OrdinalIgnoreCase) &&
                        new[] { "loneer.morning-star-prayer", "wuna.white-sun-prayer", "columbina.homesickness" }.Contains(source, StringComparer.OrdinalIgnoreCase)) owner = "Terrias";
                    selection = owner + ":" + source;
                    visual.Name = "presentation";
                    visual.Element("mode")!.Name = "presentationMode";
                    visual.Element("fit")!.Name = "fitMode";
                    Put(Section(body, "roleEntries"), selection, "object", visual);
                }
                else
                {
                    string resource = ((string?)rule.Element("image") ?? "").Trim().Replace('\\', '/').TrimStart('/');
                    if (roleId.Length == 0 || resource.Length == 0) continue;
                    string safe = new string(roleId.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
                    string id = "user.legacy." + (safe.Length == 0 ? "role" : safe) + "." + (i + 1);
                    string label = (string?)rule.Element("displayName") ?? "";
                    int priority = Math.Max(1000, Math.Min(10000, (int?)rule.Element("priority") ?? 1000));
                    visual.Name = "presentation";
                    Section(body, "manualRoleEntries", "array").Add(Property("item", "object", new[] {
                        Property("cgId","string",id),Property("displayName","string",label.Length == 0 ? "导入的技能 CG" : label),
                        Property("roleId","string",roleId),Property("signalId","string","aura.role.skill.committed"),Property("skillId","string",skill),
                        Property("resource","string",resource),Property("priority","number",priority),visual }));
                    selection = "AuraToolsExp:" + id;
                }
                Put(Section(body, "roleSelections"), context, "string", Flag(role, "enabled") && Flag(rule, "enabled") ? selection : "AuraToolsExp:role-cg.none");
            }
        }

        private static void OverlayPresentation(XElement visual, XElement layer, bool legacyTimesOnly)
        {
            foreach (var field in visual.Elements())
            {
                if (legacyTimesOnly && field.Name != "fadeIn" && field.Name != "hold" && field.Name != "fadeOut") continue;
                var value = layer.Element(field.Name);
                if (value == null || value.Value.Length == 0) continue;
                if (TypeOf(value) != TypeOf(field)) throw new InvalidDataException("Invalid CG presentation " + field.Name);
                if (TypeOf(value) == "number" && (double)value < 0) continue;
                field.Value = value.Value;
            }
        }
    }
}
