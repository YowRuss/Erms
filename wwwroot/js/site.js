// ERMS front-end helpers (vanilla JS, no dependencies).
(function () {
    "use strict";

    const $ = (sel, root = document) => root.querySelector(sel);
    const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));

    // ------------------------------------------------------------------ Sidebar (mobile)
    const sidebar = $("[data-sidebar]");
    const overlay = $("[data-sidebar-overlay]");
    function setSidebar(open) {
        if (!sidebar) return;
        sidebar.classList.toggle("-translate-x-full", !open);
        overlay?.classList.toggle("hidden", !open);
    }
    $$("[data-sidebar-open]").forEach(b => b.addEventListener("click", () => setSidebar(true)));
    $$("[data-sidebar-close]").forEach(b => b.addEventListener("click", () => setSidebar(false)));
    overlay?.addEventListener("click", () => setSidebar(false));

    // ------------------------------------------------------------------ Sidebar sections (accordion)
    // The server renders the section holding the current page open, so there is no flash on load. This only
    // reconciles what the user last chose and keeps collapsed links out of the tab order.
    (function () {
        const groups = $$("[data-nav-group]");
        if (!groups.length) return;

        const KEY = "erms.nav";
        let saved = {};
        try { saved = JSON.parse(sessionStorage.getItem(KEY) || "{}") || {}; } catch { saved = {}; }
        const save = () => { try { sessionStorage.setItem(KEY, JSON.stringify(saved)); } catch { /* private mode */ } };

        function set(group, open, animate) {
            const panel = $("[data-nav-panel]", group);
            const button = $("[data-nav-toggle]", group);
            if (!panel || !button) return;

            // Reconciling a stored choice on load should not look like the menu moved by itself.
            if (!animate) panel.style.transitionDuration = "0s";

            panel.classList.toggle("grid-rows-[1fr]", open);
            panel.classList.toggle("grid-rows-[0fr]", !open);
            button.setAttribute("aria-expanded", open ? "true" : "false");
            $("[data-nav-chevron]", button)?.classList.toggle("rotate-180", open);

            // A collapsed panel still has height 0 but its links stay focusable without this.
            const inner = panel.firstElementChild;
            if (inner) inner.inert = !open;

            // Marks a collapsed section that holds the page being viewed.
            $("[data-nav-dot]", button)?.classList.toggle("hidden", open || group.dataset.navCurrent !== "true");

            if (!animate) requestAnimationFrame(() => { panel.style.transitionDuration = ""; });
        }

        groups.forEach(group => {
            const key = group.dataset.navKey;
            // The section holding the current page always opens; every other one follows the last choice
            // made in this tab, and starts closed when there is no choice on record.
            const open = group.dataset.navCurrent === "true" || (key in saved && !!saved[key]);

            set(group, open, false);

            $("[data-nav-toggle]", group)?.addEventListener("click", function () {
                const next = this.getAttribute("aria-expanded") !== "true";
                set(group, next, true);
                saved[key] = next;
                save();
            });
        });

        // A full page load would otherwise drop a scrolled sidebar back to the top.
        const nav = groups[0].closest("nav");
        if (nav) {
            const top = Number(sessionStorage.getItem(KEY + ".scroll") || 0);
            if (top > 0) nav.scrollTop = top;
            window.addEventListener("pagehide", () => {
                try { sessionStorage.setItem(KEY + ".scroll", String(nav.scrollTop)); } catch { /* private mode */ }
            });
        }
    })();

    // ------------------------------------------------------------------ Dropdowns (<details>)
    document.addEventListener("click", e => {
        // Clicking an item closes its own menu; clicking anywhere else closes every open one.
        // Navigation would close it anyway, but not when the link points at the current page.
        const item = e.target.closest("details[data-dropdown][open] a, details[data-dropdown][open] button");
        if (item) item.closest("details[data-dropdown]").removeAttribute("open");

        $$("details[data-dropdown][open]").forEach(d => { if (!d.contains(e.target)) d.removeAttribute("open"); });
    });

    // ------------------------------------------------------------------ Alerts
    $$("[data-alert]").forEach(alert => {
        alert.querySelector("[data-alert-dismiss]")?.addEventListener("click", () => alert.remove());
        if (alert.hasAttribute("data-autohide")) {
            setTimeout(() => {
                alert.style.transition = "opacity .4s ease";
                alert.style.opacity = "0";
                setTimeout(() => alert.remove(), 400);
            }, 6000);
        }
    });

    // ------------------------------------------------------------------ Modals
    let lastTrigger = null;

    function openModal(modal, trigger) {
        if (!modal) return;
        lastTrigger = trigger || null;
        const form = modal.querySelector("form");

        if (trigger && form) {
            if (trigger.dataset.formAction) form.action = trigger.dataset.formAction;
            if (trigger.hasAttribute("data-reset")) {
                // Blank form for "New": clear values even if the page was re-rendered after a failed save.
                $$("input:not([type=hidden]):not([type=checkbox]):not([type=radio]), textarea", form).forEach(i => (i.value = i.dataset.default ?? ""));
                $$("select", form).forEach(s => (s.selectedIndex = 0));
                $$("input[type=hidden][data-clear-on-reset]", form).forEach(i => (i.value = ""));
                clearValidation(form);
            }
            if (trigger.dataset.fill) {
                clearValidation(form);
                const values = JSON.parse(trigger.dataset.fill);
                Object.entries(values).forEach(([name, value]) => {
                    const field = form.elements.namedItem(name);
                    if (field) field.value = value ?? "";
                });
            }
        }

        const title = modal.querySelector("[data-modal-title]");
        if (title && trigger?.dataset.modalTitle) title.textContent = trigger.dataset.modalTitle;

        modal.classList.remove("hidden");
        document.body.classList.add("modal-open");
        const focusTarget = modal.querySelector("[autofocus], input:not([type=hidden]), select, textarea, button");
        setTimeout(() => focusTarget?.focus(), 30);
    }

    function closeModal(modal) {
        if (!modal) return;
        modal.classList.add("hidden");
        document.body.classList.remove("modal-open");
        lastTrigger?.focus?.();
    }

    function clearValidation(form) {
        $$(".field-validation-error", form).forEach(e => { e.textContent = ""; e.className = "field-validation-valid"; });
        $$(".input-validation-error", form).forEach(e => e.classList.remove("input-validation-error"));
        $$(".validation-summary-errors", form).forEach(e => { e.innerHTML = ""; e.className = "validation-summary-valid"; });
    }

    $$("[data-modal-open]").forEach(btn =>
        btn.addEventListener("click", () => openModal($(btn.dataset.modalOpen), btn)));

    $$("[data-modal]").forEach(modal => {
        $$("[data-modal-close]", modal).forEach(el => el.addEventListener("click", () => closeModal(modal)));
        if (modal.hasAttribute("data-modal-autoshow")) openModal(modal);
    });

    document.addEventListener("keydown", e => {
        if (e.key !== "Escape") return;
        $$("[data-modal]:not(.hidden)").forEach(closeModal);
        setSidebar(false);
    });

    // ------------------------------------------------------------------ Confirm before submit
    const confirmModal = $("#confirmModal");
    let pendingForm = null;
    $$("form[data-confirm]").forEach(form => {
        form.addEventListener("submit", e => {
            if (form.dataset.confirmed === "true" || !confirmModal) return;
            e.preventDefault();
            pendingForm = form;
            confirmModal.querySelector("[data-confirm-message]").textContent = form.dataset.confirm;
            confirmModal.querySelector("[data-confirm-title]").textContent = form.dataset.confirmTitle || "Are you sure?";
            confirmModal.querySelector("[data-confirm-accept]").textContent = form.dataset.confirmButton || "Delete";
            openModal(confirmModal);
        });
    });
    confirmModal?.querySelector("[data-confirm-accept]")?.addEventListener("click", () => {
        if (!pendingForm) return;
        pendingForm.dataset.confirmed = "true";
        closeModal(confirmModal);
        pendingForm.requestSubmit ? pendingForm.requestSubmit() : pendingForm.submit();
    });

    // Prevent double submits on long operations (imports, generation).
    $$("form[data-busy-text]").forEach(form => {
        form.addEventListener("submit", () => {
            const btn = form.querySelector("button[type=submit]");
            if (!btn) return;
            setTimeout(() => { btn.disabled = true; btn.textContent = form.dataset.busyText; }, 0);
        });
    });

    // ------------------------------------------------------------------ Password visibility + strength
    $$("[data-toggle-password]").forEach(btn => {
        btn.addEventListener("click", () => {
            const input = btn.closest(".ff")?.querySelector("input");
            if (!input) return;
            const show = input.type === "password";
            input.type = show ? "text" : "password";
            btn.setAttribute("aria-label", show ? "Hide password" : "Show password");
        });
    });

    $$("[data-strength-for]").forEach(meter => {
        const input = document.getElementById(meter.dataset.strengthFor);
        const bars = $$("span", meter);
        const label = document.querySelector(`[data-strength-label="${meter.dataset.strengthFor}"]`);
        const colors = ["#ef4444", "#f59e0b", "#84cc16", "#16a34a"];
        const words = ["Too short", "Weak", "Fair", "Good", "Strong"];
        input?.addEventListener("input", () => {
            const v = input.value;
            let score = 0;
            if (v.length >= 8) {
                score = 1;
                if (v.length >= 12) score++;
                if (/[a-z]/.test(v) && /[A-Z]/.test(v)) score++;
                if (/\d/.test(v) && /[^A-Za-z0-9]/.test(v)) score++;
            }
            bars.forEach((b, i) => (b.style.backgroundColor = i < score ? colors[Math.max(0, score - 1)] : ""));
            if (label) label.textContent = v.length ? words[score] : "";
        });
    });

    // ------------------------------------------------------------------ Countdown (HTTP 429 on login)
    $$("[data-countdown]").forEach(el => {
        let seconds = parseInt(el.dataset.countdown, 10);
        const target = $("[data-countdown-target]");
        const tick = () => {
            el.textContent = String(seconds);
            if (seconds <= 0) {
                if (target) target.disabled = false;
                el.closest("[role=alert]")?.remove();
                return;
            }
            seconds--;
            setTimeout(tick, 1000);
        };
        tick();
    });

    // ------------------------------------------------------------------ JSON helper
    async function getJson(url) {
        const res = await fetch(url, { headers: { "Accept": "application/json", "X-Requested-With": "XMLHttpRequest" }, credentials: "same-origin" });
        if (!res.ok) throw new Error(`Request failed: ${res.status}`);
        return res.json();
    }

    // ------------------------------------------------------------------ PSGC cascading dropdowns
    // <div data-psgc> with selects [data-psgc-level="region|province|city|barangay"].
    // Option values are place NAMES (what PDS stores); data-id carries the PSGC row id for the next lookup.
    // data-value on a select is the saved name to restore. With data-psgc-fallback="text" the selects turn
    // into plain text boxes when no PSGC data has been imported yet (so addresses can still be typed).
    function fillSelect(select, items, placeholder) {
        select.innerHTML = "";
        select.append(new Option(placeholder, ""));
        items.forEach(item => {
            const opt = new Option(item.name, item.name);
            opt.dataset.id = item.id;
            opt.dataset.code = item.code;
            select.append(opt);
        });
    }

    function resetSelect(select, placeholder, disabled = true) {
        if (!select) return;
        select.innerHTML = "";
        select.append(new Option(placeholder, ""));
        select.disabled = disabled;
    }

    function psgcToText(group) {
        $$("select[data-psgc-level]", group).forEach(select => {
            const input = document.createElement("input");
            input.type = "text";
            input.name = select.name;
            input.id = select.id;
            input.className = select.className;
            input.placeholder = " ";
            input.maxLength = 150;
            input.value = select.dataset.value || "";
            const describedBy = select.getAttribute("aria-describedby");
            if (describedBy) input.setAttribute("aria-describedby", describedBy);
            select.replaceWith(input);
        });
    }

    async function initPsgc(group) {
        const region = $("[data-psgc-level=region]", group);
        const province = $("[data-psgc-level=province]", group);
        const city = $("[data-psgc-level=city]", group);
        const barangay = $("[data-psgc-level=barangay]", group);
        const fallback = group.dataset.psgcFallback === "text";
        const selectedId = s => s?.selectedOptions[0]?.dataset.id;
        const initial = {
            region: region?.dataset.value, province: province?.dataset.value,
            city: city?.dataset.value, barangay: barangay?.dataset.value,
        };

        // Selects a saved name; if the list no longer has it, keeps it as an extra option so it is not lost.
        // Returns true when the option has a PSGC id (so the next level can be loaded).
        const restore = (select, name) => {
            if (!select || !name) return false;
            let opt = Array.from(select.options).find(o => o.value === name);
            if (!opt) {
                opt = new Option(name, name);
                select.append(opt);
            }
            select.disabled = false;
            select.value = name;
            return Boolean(opt.dataset.id);
        };

        async function loadCities(regionId, provinceId) {
            const url = provinceId && provinceId !== "independent"
                ? `/api/psgc/cities?regionId=${regionId}&provinceId=${provinceId}`
                : `/api/psgc/cities?regionId=${regionId}`;
            const items = await getJson(url);
            fillSelect(city, items, items.length ? "Select city / municipality" : "No cities found");
            city.disabled = items.length === 0;
            resetSelect(barangay, "Select barangay");
        }

        async function onRegion() {
            resetSelect(province, "Select province");
            resetSelect(city, "Select city / municipality");
            resetSelect(barangay, "Select barangay");
            const regionId = selectedId(region);
            if (!regionId) return;

            const result = await getJson(`/api/psgc/provinces?regionId=${regionId}`);
            if (result.items.length === 0) {
                // NCR: no provinces, cities hang directly off the region.
                resetSelect(province, "Not applicable (no provinces)");
                await loadCities(regionId, null);
                return;
            }
            fillSelect(province, result.items, "Select province");
            if (result.hasIndependentCities) {
                const opt = new Option("Highly urbanized / independent cities", "");
                opt.dataset.id = "independent";
                province.append(opt);
            }
            province.disabled = false;
        }

        async function onProvince() {
            resetSelect(city, "Select city / municipality");
            resetSelect(barangay, "Select barangay");
            const provinceId = selectedId(province);
            if (provinceId) await loadCities(selectedId(region), provinceId);
        }

        async function onCity() {
            resetSelect(barangay, "Select barangay");
            const cityId = selectedId(city);
            if (!cityId) return;
            const items = await getJson(`/api/psgc/barangays?cityId=${cityId}`);
            fillSelect(barangay, items, items.length ? "Select barangay" : "No barangays found");
            barangay.disabled = items.length === 0;
        }

        region?.addEventListener("change", onRegion);
        province?.addEventListener("change", onProvince);
        city?.addEventListener("change", onCity);

        // Initial load, then restore saved names down the chain (used by edit forms).
        let regions;
        try {
            regions = await getJson("/api/psgc/regions");
        } catch {
            if (fallback) { psgcToText(group); return; }
            fillSelect(region, [], "Could not load regions");
            return;
        }

        if (regions.length === 0 && fallback) {
            psgcToText(group);
            return;
        }

        fillSelect(region, regions, regions.length ? "Select region" : "No PSGC data imported yet");
        region.disabled = regions.length === 0;
        resetSelect(province, "Select province");
        resetSelect(city, "Select city / municipality");
        resetSelect(barangay, "Select barangay");

        if (!initial.region) return;
        try {
            if (restore(region, initial.region)) await onRegion();
            if (initial.province) {
                if (restore(province, initial.province)) await onProvince();
            } else if (initial.city && province && !province.disabled) {
                const independent = Array.from(province.options).find(o => o.dataset.id === "independent");
                if (independent) { independent.selected = true; await onProvince(); }
            }
            if (initial.city && restore(city, initial.city)) await onCity();
            restore(barangay, initial.barangay);
        } catch {
            // Keep whatever was restored; the saved names are still selected.
        }
    }

    $$("[data-psgc]").filter(group => $("[data-psgc-level]", group)).forEach(initPsgc);

    // ------------------------------------------------------------------ DepEd school autocomplete
    // <div data-school-search> containing input[data-school-input] and input[type=hidden][data-school-id].
    function initSchoolSearch(wrapper) {
        if (wrapper.dataset.schoolReady) return;
        wrapper.dataset.schoolReady = "true";
        const input = $("[data-school-input]", wrapper);
        const hiddenId = $("[data-school-id]", wrapper);
        if (!input) return;
        const list = document.createElement("div");
        list.className = "ac-list hidden";
        list.setAttribute("role", "listbox");
        wrapper.append(list);
        input.setAttribute("aria-autocomplete", "list");

        let timer = null;
        let items = [];
        let active = -1;

        const close = () => { list.classList.add("hidden"); active = -1; input.setAttribute("aria-expanded", "false"); };

        function render() {
            list.innerHTML = "";
            if (items.length === 0) {
                list.innerHTML = '<p class="px-3 py-2 text-sm text-slate-500">No matching school. You can type the name manually.</p>';
            }
            items.forEach((s, i) => {
                const btn = document.createElement("button");
                btn.type = "button";
                btn.className = "ac-item";
                btn.setAttribute("role", "option");
                btn.setAttribute("aria-selected", String(i === active));
                btn.innerHTML = `<span></span><small></small>`;
                btn.querySelector("span").textContent = s.name;
                btn.querySelector("small").textContent = [s.id, s.municipality, s.division].filter(Boolean).join(" · ");
                btn.addEventListener("mousedown", e => { e.preventDefault(); pick(i); });
                list.append(btn);
            });
            list.classList.remove("hidden");
            input.setAttribute("aria-expanded", "true");
        }

        function pick(i) {
            const s = items[i];
            if (!s) return;
            input.value = s.name;
            if (hiddenId) hiddenId.value = s.id;
            close();
            input.dispatchEvent(new CustomEvent("school:selected", { detail: s, bubbles: true }));
            input.dispatchEvent(new Event("change", { bubbles: true }));
        }

        input.addEventListener("input", () => {
            if (hiddenId) hiddenId.value = "";
            clearTimeout(timer);
            const q = input.value.trim();
            if (q.length < 2) { close(); return; }
            timer = setTimeout(async () => {
                try {
                    items = await getJson(`/api/schools/search?q=${encodeURIComponent(q)}&limit=10`);
                    active = -1;
                    render();
                } catch { close(); }
            }, 250);
        });

        input.addEventListener("keydown", e => {
            if (list.classList.contains("hidden")) return;
            if (e.key === "ArrowDown") { e.preventDefault(); active = Math.min(items.length - 1, active + 1); render(); }
            else if (e.key === "ArrowUp") { e.preventDefault(); active = Math.max(0, active - 1); render(); }
            else if (e.key === "Enter" && active >= 0) { e.preventDefault(); pick(active); }
            else if (e.key === "Escape") { close(); }
        });

        input.addEventListener("blur", () => setTimeout(close, 120));
    }

    $$("[data-school-search]").forEach(initSchoolSearch);

    // ------------------------------------------------------------------ Show / hide / enable by another field
    // data-show-if="Name=value" or "A=true|B=true" (any match shows it). Hidden fields stay in the form;
    // the server ignores values that do not apply (e.g. details of a question answered No).
    // data-enable-if (on a <fieldset> or control) uses the same rule but disables instead of hiding,
    // like the printed form where every box stays visible.
    function controlValue(root, name) {
        const els = $$("[name]", root).filter(el => el.name === name);
        if (els.length === 0) return null;
        const first = els[0];
        if (first.type === "radio") return els.find(el => el.checked)?.value ?? "";
        if (first.type === "checkbox") return first.checked ? "true" : "false";
        return first.value;
    }

    function ruleMatches(rules, scope) {
        return rules.split("|").some(rule => {
            const at = rule.lastIndexOf("=");
            const value = controlValue(scope, rule.slice(0, at));
            return value === null || value === rule.slice(at + 1);
        });
    }

    function applyShowIf(root = document) {
        $$("[data-show-if]:not([data-show-if=''])", root).forEach(el => {
            el.classList.toggle("hidden", !ruleMatches(el.dataset.showIf, el.closest("form") || document));
        });
        $$("[data-enable-if]:not([data-enable-if=''])", root).forEach(el => {
            el.disabled = !ruleMatches(el.dataset.enableIf, el.closest("form") || document);
        });
    }

    document.addEventListener("change", e => {
        const form = e.target.closest?.("form");
        if (form && $("[data-show-if], [data-enable-if]", form)) applyShowIf(form);
    });
    applyShowIf();

    // ------------------------------------------------------------------ Repeating rows (PDS lists)
    // <div data-list-editor data-prefix="Rows" data-max-rows="40"> with [data-list-rows] > [data-list-row],
    // <template data-list-template> (inputs named Prefix[__index__][Field]), [data-list-add], [data-list-remove].
    // Rows are renumbered after every add/remove so the posted indexes are always 0..n-1.
    function reindexRows(editor) {
        const prefix = editor.dataset.prefix;
        const nameRe = new RegExp("^" + prefix + "\\[(?:\\d+|__index__)\\]");
        const idRe = new RegExp("^" + prefix + "_(?:\\d+|__index__)_");
        const rows = $$("[data-list-row]", $("[data-list-rows]", editor));

        rows.forEach((row, i) => {
            const id = `${prefix}_${i}_`;
            $$("[name]", row).forEach(el => { el.name = el.name.replace(nameRe, `${prefix}[${i}]`); });
            $$("[id]", row).forEach(el => { el.id = el.id.replace(idRe, id); });
            $$("label[for]", row).forEach(el => { el.htmlFor = el.htmlFor.replace(idRe, id); });
            $$("[aria-describedby]", row).forEach(el =>
                el.setAttribute("aria-describedby", el.getAttribute("aria-describedby").replace(idRe, id)));
            const number = $("[data-row-number]", row);
            if (number) number.textContent = String(i + 1);
        });

        const max = parseInt(editor.dataset.maxRows || "0", 10);
        const full = max > 0 && rows.length >= max;
        $("[data-list-empty]", editor)?.classList.toggle("hidden", rows.length > 0);
        $("[data-list-add]", editor)?.classList.toggle("hidden", full);
        $("[data-list-limit]", editor)?.classList.toggle("hidden", !full);
    }

    $$("[data-list-editor]").forEach(editor => {
        const rowsBox = $("[data-list-rows]", editor);
        const template = $("template[data-list-template]", editor);
        const changed = () => editor.closest("form")?.dispatchEvent(new Event("change", { bubbles: true }));

        editor.addEventListener("click", e => {
            const remove = e.target.closest("[data-list-remove]");
            if (remove) {
                remove.closest("[data-list-row]")?.remove();
                reindexRows(editor);
                changed();
                return;
            }

            if (e.target.closest("[data-list-add]") && template) {
                const fragment = template.content.cloneNode(true);
                const row = fragment.querySelector("[data-list-row]");
                rowsBox.append(fragment);
                reindexRows(editor);
                $$("[data-school-search]", row).forEach(initSchoolSearch);
                applyShowIf(row);
                row.scrollIntoView({ block: "nearest", behavior: "smooth" });
                row.querySelector("input:not([type=hidden]), select, textarea")?.focus({ preventScroll: true });
                changed();
            }
        });

        reindexRows(editor);
    });

    // ------------------------------------------------------------------ Unsaved-changes guard
    $$("form[data-dirty-guard]").forEach(form => {
        let dirty = form.dataset.dirtyGuard === "dirty";
        const mark = () => { dirty = true; };
        form.addEventListener("input", mark);
        form.addEventListener("change", mark);
        form.addEventListener("submit", () => { dirty = false; });
        window.addEventListener("beforeunload", e => {
            if (!dirty) return;
            e.preventDefault();
            e.returnValue = "";
        });
    });

    // ------------------------------------------------------------------ Image upload preview (PDS page 4)
    $$("input[type=file][data-image-input]").forEach(input => {
        const card = input.closest("[data-image-card]") || input.parentElement;
        const img = $("[data-image-preview]", card);
        const placeholder = $("[data-image-placeholder]", card);
        const error = $("[data-image-error]", card);
        const original = img?.getAttribute("src");
        const max = parseInt(input.dataset.maxBytes || "0", 10);

        const show = src => {
            if (!img) return;
            if (src) { img.src = src; img.classList.remove("hidden"); placeholder?.classList.add("hidden"); }
            else { img.removeAttribute("src"); img.classList.add("hidden"); placeholder?.classList.remove("hidden"); }
        };
        const fail = message => {
            input.value = "";
            show(original);
            if (error) { error.textContent = message; error.classList.remove("hidden"); }
        };

        input.addEventListener("change", () => {
            error?.classList.add("hidden");
            const file = input.files?.[0];
            if (!file) { show(original); return; }
            if (!/^image\/(png|jpeg)$/.test(file.type)) { fail("Choose a JPG or PNG image."); return; }
            if (max && file.size > max) { fail(`This file is ${(file.size / 1048576).toFixed(1)} MB; the limit is ${Math.round(max / 1048576)} MB.`); return; }
            show(URL.createObjectURL(file));
        });
    });

    // ------------------------------------------------------------------ After a failed save, bring the first error into view
    if ($("[data-pds-errors]")) {
        const first = $(".input-validation-error") || $(".field-validation-error:not(.hidden)");
        if (first) {
            first.scrollIntoView({ block: "center" });
            if (first.matches("input, select, textarea")) first.focus({ preventScroll: true });
        }
    }
})();