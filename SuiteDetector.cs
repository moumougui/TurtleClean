using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GeekPlus
{
    public class AppSuiteGroup
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Tag { get; set; }
        public string Description { get; set; }
        public bool IsKnownBundle { get; set; }
        public List<InstalledApp> Apps { get; set; }
        public HashSet<string> SameDayBundledIds { get; set; }

        public AppSuiteGroup()
        {
            Apps = new List<InstalledApp>();
            SameDayBundledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Name = "";
            Tag = "";
            Description = "";
        }

        public long TotalBytes
        {
            get
            {
                long sum = 0;
                foreach (InstalledApp a in Apps) sum += a.EffectiveBytes;
                return sum;
            }
        }
    }

    public static class SuiteDetector
    {
        private class KnownSuiteRule
        {
            public string Id;
            public string Name;
            public string Description;
            public string[] NameKeywords;
            public string[] PublisherKeywords;
            public string[] CoreLastKeywords; // Security/core apps uninstalled last in batch
        }

        private static readonly KnownSuiteRule[] KnownRules =
        {
            new KnownSuiteRule
            {
                Id = "SUITE_360",
                Name = "360 全家桶",
                Description = "奇虎 360 系软件及常见关联组件（安全卫士/杀毒排在最后卸载）",
                NameKeywords = new[] { "360", "鲁大师", "ludashi", "奇虎" },
                PublisherKeywords = new[] { "360", "qihoo", "奇虎", "奇富", "北京奇虎", "鲁大师" },
                CoreLastKeywords = new[] { "安全卫士", "杀毒", "360safe", "360sd" }
            },
            new KnownSuiteRule
            {
                Id = "SUITE_2345",
                Name = "2345 全家桶",
                Description = "2345 浏览器、好压、看图王、输入法、安全卫士等关联软件",
                NameKeywords = new[] { "2345", "好压", "haozip", "看图王", "王牌输入法" },
                PublisherKeywords = new[] { "2345", "二三四五", "上海二三四五" },
                CoreLastKeywords = new[] { "安全卫士", "2345pcsafe" }
            },
            new KnownSuiteRule
            {
                Id = "SUITE_KINGSOFT",
                Name = "金山 / 毒霸 / 猎豹家族",
                Description = "金山毒霸、猎豹浏览器、驱动精灵、WPS 等（可取消勾选保留想留的软件）",
                NameKeywords = new[] { "金山毒霸", "金山卫士", "猎豹", "驱动精灵", "duba", "liebao" },
                PublisherKeywords = new[] { "kingsoft", "金山", "猎豹", "cheetah mobile", "beijing kingsoft" },
                CoreLastKeywords = new[] { "金山毒霸", "金山卫士", "duba" }
            },
            new KnownSuiteRule
            {
                Id = "SUITE_BAIDU",
                Name = "百度家族",
                Description = "百度网盘、百度输入法、百度卫士、百度杀毒等",
                NameKeywords = new[] { "百度", "baidu" },
                PublisherKeywords = new[] { "baidu", "百度" },
                CoreLastKeywords = new[] { "卫士", "杀毒" }
            },
            new KnownSuiteRule
            {
                Id = "SUITE_SOGOU",
                Name = "搜狗家族",
                Description = "搜狗输入法、搜狗浏览器、搜狗壁纸等",
                NameKeywords = new[] { "搜狗", "sogou" },
                PublisherKeywords = new[] { "sogou", "搜狗" },
                CoreLastKeywords = new string[0]
            },
            new KnownSuiteRule
            {
                Id = "SUITE_TENCENT",
                Name = "腾讯 / WeGame 家族",
                Description = "QQ、微信、WeGame、腾讯电脑管家、腾讯会议、无畏契约等（请仔细勾选）",
                NameKeywords = new[] { "腾讯", "wegame", "qq", "微信", "weixin", "wechat", "wemeet", "电脑管家", "无畏契约" },
                PublisherKeywords = new[] { "tencent", "腾讯" },
                CoreLastKeywords = new[] { "电脑管家", "qqpcmgr" }
            },
            new KnownSuiteRule
            {
                Id = "SUITE_ADOBE",
                Name = "Adobe 家族",
                Description = "Adobe Creative Cloud 及相关组件",
                NameKeywords = new[] { "adobe" },
                PublisherKeywords = new[] { "adobe" },
                CoreLastKeywords = new[] { "creative cloud" }
            }
        };

        public static List<AppSuiteGroup> DetectSuites(List<InstalledApp> allApps, InstalledApp focusApp)
        {
            var groups = new List<AppSuiteGroup>();
            if (allApps == null || allApps.Count == 0) return groups;

            var assignedToKnown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Known Bundle Suites (even 1 app for 360/2345 is surfaced, >=2 for others)
            foreach (KnownSuiteRule rule in KnownRules)
            {
                var matched = new List<InstalledApp>();
                foreach (InstalledApp app in allApps)
                {
                    if (MatchesRule(app, rule))
                        matched.Add(app);
                }
                int minCount = (rule.Id == "SUITE_360" || rule.Id == "SUITE_2345") ? 1 : 2;
                if (matched.Count >= minCount)
                {
                    var grp = new AppSuiteGroup
                    {
                        Id = rule.Id,
                        Name = rule.Name,
                        Tag = (rule.Id == "SUITE_360" || rule.Id == "SUITE_2345") ? "常见捆绑家族" : "品牌家族",
                        Description = rule.Description,
                        IsKnownBundle = true,
                        Apps = OrderAppsForUninstall(matched, rule.CoreLastKeywords)
                    };
                    MarkSameDayBundles(grp);
                    groups.Add(grp);
                    foreach (InstalledApp a in matched) assignedToKnown.Add(a.Id);
                }
            }

            // 2. Shared Parent Directory clusters (e.g. multiple apps installed under same custom vendor dir)
            var byParentDir = new Dictionary<string, List<InstalledApp>>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledApp app in allApps)
            {
                if (assignedToKnown.Contains(app.Id)) continue;
                string parent = GetVendorParentDir(app.InstallLocation);
                if (string.IsNullOrEmpty(parent)) continue;
                List<InstalledApp> bucket;
                if (!byParentDir.TryGetValue(parent, out bucket))
                {
                    bucket = new List<InstalledApp>();
                    byParentDir[parent] = bucket;
                }
                bucket.Add(app);
            }

            var assignedToParent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<InstalledApp>> kv in byParentDir)
            {
                if (kv.Value.Count < 2) continue;
                string folderName = Path.GetFileName(kv.Key);
                if (string.IsNullOrEmpty(folderName)) continue;
                var grp = new AppSuiteGroup
                {
                    Id = "DIR_" + kv.Key.GetHashCode(),
                    Name = folderName + "（同目录软件组）",
                    Tag = "共享父目录",
                    Description = "以下软件均安装在同一个父目录：" + kv.Key,
                    IsKnownBundle = false,
                    Apps = OrderAppsForUninstall(kv.Value, null)
                };
                MarkSameDayBundles(grp);
                groups.Add(grp);
                foreach (InstalledApp a in kv.Value) assignedToParent.Add(a.Id);
            }

            // 3. Generic Same-Publisher clusters (>= 2 apps from same vendor)
            var byPub = new Dictionary<string, List<InstalledApp>>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledApp app in allApps)
            {
                if (assignedToKnown.Contains(app.Id) || assignedToParent.Contains(app.Id)) continue;
                string normPub = NormalizePublisher(app.Publisher);
                if (string.IsNullOrEmpty(normPub) || normPub.Length < 3) continue;
                // Exclude generic OS / runtime publishers so user doesn't see giant Microsoft C++ redist list as a "bundle"
                if (normPub.Equals("Steam", StringComparison.OrdinalIgnoreCase)) continue;

                List<InstalledApp> bucket;
                if (!byPub.TryGetValue(normPub, out bucket))
                {
                    bucket = new List<InstalledApp>();
                    byPub[normPub] = bucket;
                }
                bucket.Add(app);
            }

            foreach (KeyValuePair<string, List<InstalledApp>> kv in byPub.OrderByDescending(k => k.Value.Count))
            {
                if (kv.Value.Count < 2) continue;
                var grp = new AppSuiteGroup
                {
                    Id = "PUB_" + kv.Key,
                    Name = kv.Key,
                    Tag = "同厂商分组",
                    Description = string.Format("来自发布者“{0}”的 {1} 个已安装程序", kv.Key, kv.Value.Count),
                    IsKnownBundle = false,
                    Apps = OrderAppsForUninstall(kv.Value, null)
                };
                MarkSameDayBundles(grp);
                groups.Add(grp);
            }

            // 4. If user right-clicked a specific app and asked to find same-day bundled apps, add a "同日安装" group!
            if (focusApp != null)
            {
                string focusDay = ExtractDateOnly(focusApp.InstallDate);
                if (!string.IsNullOrEmpty(focusDay))
                {
                    var sameDay = allApps.Where(a => ExtractDateOnly(a.InstallDate) == focusDay).ToList();
                    if (sameDay.Count >= 2)
                    {
                        var dayGrp = new AppSuiteGroup
                        {
                            Id = "SAMEDAY_" + focusDay,
                            Name = string.Format("同期安装（{0}）", focusDay),
                            Tag = "同日安装",
                            Description = string.Format("与“{0}”在同一天（{1}）安装的 {2} 个程序，便于揪出连带捆绑软件", focusApp.DisplayName, focusDay, sameDay.Count),
                            IsKnownBundle = true,
                            Apps = OrderAppsForUninstall(sameDay, null)
                        };
                        foreach (InstalledApp a in sameDay) dayGrp.SameDayBundledIds.Add(a.Id);
                        groups.Insert(0, dayGrp);
                    }
                }
            }

            // Sort: known bundles first, then by app count descending
            return groups
                .OrderByDescending(g => focusApp != null && g.Apps.Any(a => a.Id == focusApp.Id) ? 1 : 0)
                .ThenByDescending(g => g.IsKnownBundle ? 1 : 0)
                .ThenByDescending(g => g.Apps.Count)
                .ToList();
        }

        public static List<InstalledApp> OrderAppsForUninstall(List<InstalledApp> apps, string[] coreLastKeywords)
        {
            if (apps == null) return new List<InstalledApp>();
            return apps.OrderBy(a => IsCoreLastApp(a, coreLastKeywords) ? 1 : 0)
                       .ThenByDescending(a => a.EffectiveBytes)
                       .ToList();
        }

        private static bool IsCoreLastApp(InstalledApp app, string[] coreLastKeywords)
        {
            string dn = app.DisplayName ?? "";
            if (coreLastKeywords != null)
            {
                foreach (string kw in coreLastKeywords)
                {
                    if (dn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            // Global fallback: self-protecting security suites always uninstall last
            return dn.IndexOf("安全卫士", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   dn.IndexOf("杀毒", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   dn.IndexOf("电脑管家", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   dn.IndexOf("金山毒霸", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesRule(InstalledApp app, KnownSuiteRule rule)
        {
            string dn = app.DisplayName ?? "";
            string pub = app.Publisher ?? "";
            foreach (string kw in rule.NameKeywords)
            {
                if (dn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            foreach (string kw in rule.PublisherKeywords)
            {
                if (pub.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static void MarkSameDayBundles(AppSuiteGroup grp)
        {
            var dayCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledApp a in grp.Apps)
            {
                string d = ExtractDateOnly(a.InstallDate);
                if (string.IsNullOrEmpty(d)) continue;
                int c;
                dayCounts[d] = dayCounts.TryGetValue(d, out c) ? c + 1 : 1;
            }
            foreach (InstalledApp a in grp.Apps)
            {
                string d = ExtractDateOnly(a.InstallDate);
                int c;
                if (!string.IsNullOrEmpty(d) && dayCounts.TryGetValue(d, out c) && c >= 2)
                    grp.SameDayBundledIds.Add(a.Id);
            }
        }

        private static string ExtractDateOnly(string installDate)
        {
            if (string.IsNullOrWhiteSpace(installDate)) return "";
            string s = installDate.Trim();
            if (s.Length >= 10 && s[4] == '-' && s[7] == '-') return s.Substring(0, 10);
            return "";
        }

        private static string GetVendorParentDir(string installLoc)
        {
            if (string.IsNullOrWhiteSpace(installLoc)) return "";
            try
            {
                string norm = SafePathHelper.NormalizeDir(installLoc);
                if (string.IsNullOrEmpty(norm)) return "";
                string parent = Path.GetDirectoryName(norm);
                if (string.IsNullOrEmpty(parent)) return "";
                // Parent itself must be a safe non-root / non-ProgramFiles vendor directory
                if (!SafePathHelper.IsSafeAppDirectory(parent)) return "";
                // Skip generic cache / installer / game-root dirs
                string leaf = (Path.GetFileName(parent) ?? "").ToLowerInvariant();
                if (leaf == "common" || leaf == "rail_apps" || leaf == "programs" || leaf == "appdata" ||
                    leaf == "local" || leaf == "roaming" || leaf == "package cache" ||
                    leaf == "installshield installation information" || leaf == "installer" || leaf == "installer2")
                    return "";
                return SafePathHelper.NormalizeDir(parent);
            }
            catch { return ""; }
        }

        private static string NormalizePublisher(string pub)
        {
            if (string.IsNullOrWhiteSpace(pub)) return "";
            string s = pub.Trim();
            string[] suffixes = { ", Inc.", " Inc.", ", Ltd.", " Ltd.", " Co., Ltd.", " Corporation", " Corp.", " LLC", " GmbH" };
            foreach (string suf in suffixes)
            {
                if (s.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
                    s = s.Substring(0, s.Length - suf.Length).Trim();
            }
            return s;
        }
    }
}
