(() => {
    if (window.__bloomLibraryFilterLoaded) {
        return;
    }
    window.__bloomLibraryFilterLoaded = true;

    const currentScriptSrc = document.currentScript?.src || '';
    const sourcesEndpoint = currentScriptSrc
        ? currentScriptSrc.replace(/\/Bloom\/Web\/library-filter\.js(?:\?.*)?$/i, '/Bloom/Sources')
        : '../Bloom/Sources';

    const CACHE_TTL_MS = 15000;
    const cache = new Map();
    const inflight = new Map();
    let lastToken = null;
    let isExpanded = false;
    let reconciling = false;
    let scheduled = false;

    function getAccessToken() {
        if (window.ApiClient && typeof window.ApiClient.accessToken === 'function') {
            const token = window.ApiClient.accessToken();
            if (token) {
                return token;
            }
        }
        try {
            const raw = localStorage.getItem('jellyfin_credentials');
            if (raw) {
                const parsed = JSON.parse(raw);
                const server = parsed?.Servers?.find(s => s && s.AccessToken) || parsed?.Servers?.[0];
                if (server?.AccessToken) {
                    return server.AccessToken;
                }
            }
        } catch {
            // Ignore storage errors.
        }
        return null;
    }

    function ensureStyle() {
        if (document.getElementById('bloom-library-filter-style')) {
            return;
        }
        const style = document.createElement('style');
        style.id = 'bloom-library-filter-style';
        style.textContent = [
            '.bloom-hidden { display: none !important; }',
            '.bloom-source-details { padding: 16px; border-top: 1px solid rgba(128, 128, 128, 0.22); }',
            '.bloom-source-group { display: flex; flex-direction: column; gap: 2px; }',
            '.bloom-source-option { display: flex; align-items: center; gap: 10px; padding: 6px 2px; cursor: pointer; font-size: 1rem; line-height: 1.5; user-select: none; }',
            '.bloom-source-option:hover { opacity: 0.9; }',
            '.bloom-source-checkbox { width: 18px; height: 18px; margin: 0; flex-shrink: 0; cursor: pointer; accent-color: var(--jf-palette-primary-main, #00a4dc); }',
            '.bloom-source-label { overflow-wrap: anywhere; word-break: break-word; }'
        ].join('\n');
        (document.head || document.documentElement).appendChild(style);
    }

    function findFiber(el) {
        if (!el) {
            return null;
        }
        const keys = Object.keys(el);
        for (let i = 0; i < keys.length; i++) {
            if (keys[i].startsWith('__reactFiber$') || keys[i].startsWith('__reactInternalInstance$')) {
                return el[keys[i]];
            }
        }
        return null;
    }

    function findFilterPropsFromElement(el) {
        let fiber = findFiber(el);
        for (let depth = 0; fiber && depth < 45; depth++) {
            const props = fiber.memoizedProps;
            if (props && typeof props.setLibraryViewSettings === 'function' && 'libraryViewSettings' in props) {
                return props;
            }
            fiber = fiber.return;
        }
        return null;
    }

    function findFilterProps() {
        const candidates = [
            document.querySelector('button[aria-describedby="filter-popover"]'),
            document.querySelector('#filter-popover [data-testid="sentinelStart"]'),
            document.querySelector('#filter-popover .MuiPopover-paper'),
            document.getElementById('filter-popover')
        ];
        for (let i = 0; i < candidates.length; i++) {
            const props = findFilterPropsFromElement(candidates[i]);
            if (props) {
                return props;
            }
        }
        return null;
    }

    function findToolbarFilterProps() {
        const icon = document.querySelector('svg[data-testid="FilterAltIcon"]');
        return findFilterPropsFromElement(icon?.closest('button'));
    }

    function queryKey(parentId, itemType) {
        const types = Array.isArray(itemType) ? itemType.join(',') : (itemType || '');
        return (parentId || '') + '|' + types;
    }

    function loadSources(parentId, itemType) {
        const token = getAccessToken();
        if (token !== lastToken) {
            lastToken = token;
            cache.clear();
            inflight.clear();
        }

        const key = queryKey(parentId, itemType);
        const entry = cache.get(key);
        if (entry && Date.now() - entry.at < CACHE_TTL_MS) {
            return Promise.resolve(entry.data);
        }
        if (inflight.has(key)) {
            return inflight.get(key);
        }

        const url = new URL(sourcesEndpoint, window.location.href);
        if (parentId) {
            url.searchParams.set('parentId', parentId);
        }
        const types = Array.isArray(itemType) ? itemType.join(',') : (itemType || '');
        if (types) {
            url.searchParams.set('includeItemTypes', types);
        }

        const headers = {};
        if (token) {
            headers.Authorization = 'MediaBrowser Token="' + token + '"';
        }

        const req = fetch(url.toString(), { headers })
            .then(res => (res.ok ? res.json() : null))
            .then(raw => normalizeSourcesPayload(raw))
            .then(data => {
                if (data) {
                    cache.set(key, { at: Date.now(), data });
                }
                inflight.delete(key);
                return data;
            })
            .catch(() => {
                inflight.delete(key);
                return null;
            });

        inflight.set(key, req);
        return req;
    }

    function normalizeSourcesPayload(raw) {
        if (!raw || typeof raw !== 'object') {
            return null;
        }
        const rawSources = raw.Sources || raw.sources || [];
        const sources = rawSources.map(s => ({
            id: s.Id ?? s.id,
            isLocal: Boolean(s.IsLocal ?? s.isLocal),
            name: s.Name ?? s.name ?? null,
            tag: s.Tag ?? s.tag ?? '',
            matchTags: s.MatchTags ?? s.matchTags ?? []
        }));
        const hiddenTags = raw.HiddenTags ?? raw.hiddenTags ?? [];
        const hasOtherTags = Boolean(raw.HasOtherTags ?? raw.hasOtherTags);
        return { sources, hiddenTags, hasOtherTags };
    }

    function isFrenchUi(paper) {
        const statusText = paper?.querySelector('#filtersStatus-header')?.textContent?.trim();
        if (statusText) {
            if (/^filtres$/i.test(statusText)) {
                return true;
            }
            if (/^filters$/i.test(statusText)) {
                return false;
            }
        }
        const locale = (window.globalize?.getCurrentLocale?.() || document.documentElement.lang || navigator.language || '').toLowerCase();
        return locale.startsWith('fr');
    }

    function getLabels(paper) {
        return isFrenchUi(paper)
            ? { category: 'Serveur', local: 'Ce serveur' }
            : { category: 'Server', local: 'This server' };
    }

    function isSourceChecked(source, activeTags) {
        if (!Array.isArray(activeTags) || activeTags.length === 0) {
            return false;
        }
        const matchSet = new Set((source.matchTags || [source.tag]).map(t => String(t).trim().toLowerCase()));
        return activeTags.some(t => matchSet.has(String(t).trim().toLowerCase()));
    }

    function updateExpansionDom(accordion, summary, details) {
        const icon = summary.querySelector('.MuiAccordionSummary-expandIconWrapper');
        const content = summary.querySelector('.MuiAccordionSummary-content');
        accordion.classList.toggle('Mui-expanded', isExpanded);
        summary.classList.toggle('Mui-expanded', isExpanded);
        if (icon) {
            icon.classList.toggle('Mui-expanded', isExpanded);
        }
        if (content) {
            content.classList.toggle('Mui-expanded', isExpanded);
        }
        summary.setAttribute('aria-expanded', isExpanded ? 'true' : 'false');
        details.classList.toggle('bloom-hidden', !isExpanded);
    }

    function hideSourceTagsInTagsAccordion(paper, data) {
        const tagsHeader = paper.querySelector('#filtersTags-header');
        const tagsAccordion = tagsHeader?.closest('.MuiAccordion-root');
        if (!tagsAccordion) {
            return;
        }

        tagsAccordion.classList.toggle('bloom-hidden', !data.hasOtherTags);
        if (!data.hasOtherTags) {
            return;
        }

        const hiddenSet = new Set((data.hiddenTags || []).map(t => String(t).trim().toLowerCase()));
        const details = tagsAccordion.querySelector('#filtersTags-content, .MuiAccordionDetails-root');
        if (!details) {
            return;
        }

        const labels = details.querySelectorAll('label');
        for (let i = 0; i < labels.length; i++) {
            const label = labels[i];
            const input = label.querySelector('input');
            const val = (input?.value || '').trim().toLowerCase();
            const txt = (label.textContent || '').trim().toLowerCase();
            label.classList.toggle('bloom-hidden', hiddenSet.has(val) || hiddenSet.has(txt));
        }
    }

    function createSourcesAccordion(paper, firstAccordion, labels) {
        const templateSummary = firstAccordion.querySelector('.MuiAccordionSummary-root');
        if (!templateSummary) {
            return null;
        }

        const accordion = firstAccordion.cloneNode(false);
        accordion.id = 'bloomSources-accordion';
        accordion.classList.remove('Mui-expanded');

        const summary = templateSummary.cloneNode(true);
        summary.id = 'bloomSources-header';
        summary.setAttribute('aria-controls', 'bloomSources-content');
        summary.setAttribute('aria-expanded', 'false');
        summary.classList.remove('Mui-expanded');
        summary.querySelector('.MuiAccordionSummary-expandIconWrapper')?.classList.remove('Mui-expanded');
        summary.querySelector('.MuiAccordionSummary-content')?.classList.remove('Mui-expanded');

        // The title is the Typography inside the summary's content span, not the span itself: replacing the
        // span's text would drop the Typography and its font size.
        const content = summary.querySelector('.MuiAccordionSummary-content');
        const titleNode = content?.querySelector('.MuiTypography-root, p') || content;
        if (titleNode) {
            titleNode.textContent = labels.category;
        }

        const details = document.createElement('div');
        details.id = 'bloomSources-content';
        details.className = 'MuiAccordionDetails-root bloom-source-details bloom-hidden';
        details.setAttribute('role', 'region');
        details.setAttribute('aria-labelledby', 'bloomSources-header');

        const group = document.createElement('div');
        group.className = 'bloom-source-group';
        details.appendChild(group);

        summary.addEventListener('click', () => {
            const next = !isExpanded;
            if (next) {
                const openNative = paper.querySelector('.MuiAccordionSummary-root.Mui-expanded:not(#bloomSources-header)');
                if (openNative) {
                    openNative.click();
                }
            }
            isExpanded = next;
            updateExpansionDom(accordion, summary, details);
        });

        if (!paper.dataset.bloomBound) {
            paper.dataset.bloomBound = '1';
            paper.addEventListener('click', (event) => {
                const target = event.target instanceof Element ? event.target.closest('.MuiAccordionSummary-root') : null;
                if (target && target.id !== 'bloomSources-header' && isExpanded) {
                    isExpanded = false;
                    const acc = paper.querySelector('#bloomSources-accordion');
                    const sum = paper.querySelector('#bloomSources-header');
                    const det = paper.querySelector('#bloomSources-content');
                    if (acc && sum && det) {
                        updateExpansionDom(acc, sum, det);
                    }
                }
            });
        }

        accordion.appendChild(summary);
        accordion.appendChild(details);
        return accordion;
    }

    function renderSourceOptions(group, sources, labels, activeTags) {
        const signature = sources.map(s => s.id + ':' + (s.name || labels.local)).join('|');
        if (group.dataset.signature !== signature) {
            group.dataset.signature = signature;
            group.innerHTML = '';
            for (let i = 0; i < sources.length; i++) {
                const source = sources[i];
                const option = document.createElement('label');
                option.className = 'bloom-source-option';

                const checkbox = document.createElement('input');
                checkbox.type = 'checkbox';
                checkbox.className = 'bloom-source-checkbox';
                checkbox.dataset.sourceId = source.id;
                checkbox.value = source.tag;
                checkbox.checked = isSourceChecked(source, activeTags);

                checkbox.addEventListener('change', () => {
                    const currentProps = findFilterProps();
                    if (!currentProps || typeof currentProps.setLibraryViewSettings !== 'function') {
                        return;
                    }
                    const matchSet = new Set((source.matchTags || [source.tag]).map(t => String(t).trim().toLowerCase()));
                    currentProps.setLibraryViewSettings(prev => {
                        const existing = Array.isArray(prev?.Filters?.Tags) ? prev.Filters.Tags : [];
                        const wasChecked = existing.some(t => matchSet.has(String(t).trim().toLowerCase()));
                        const remaining = existing.filter(t => !matchSet.has(String(t).trim().toLowerCase()));
                        const nextTags = wasChecked ? remaining : [...remaining, source.tag];
                        return {
                            ...prev,
                            StartIndex: 0,
                            Filters: {
                                ...prev?.Filters,
                                Tags: nextTags.length ? nextTags : undefined
                            }
                        };
                    });
                    requestAnimationFrame(scheduleSync);
                });

                const text = document.createElement('span');
                text.className = 'bloom-source-label';
                text.textContent = source.isLocal ? labels.local : (source.name || source.id);

                option.appendChild(checkbox);
                option.appendChild(text);
                group.appendChild(option);
            }
        } else {
            const checkboxes = group.querySelectorAll('.bloom-source-checkbox');
            for (let i = 0; i < checkboxes.length && i < sources.length; i++) {
                checkboxes[i].checked = isSourceChecked(sources[i], activeTags);
            }
        }
    }

    function applyToPopover(popover, props, data) {
        const paper = popover.querySelector('.MuiPopover-paper');
        if (!paper || !data) {
            return;
        }

        reconciling = true;
        try {
            ensureStyle();
            hideSourceTagsInTagsAccordion(paper, data);

            const existing = paper.querySelector('#bloomSources-accordion');
            if (!Array.isArray(data.sources) || data.sources.length <= 1) {
                if (existing) {
                    existing.remove();
                }
                return;
            }

            const firstAccordion = paper.querySelector('.MuiAccordion-root:not(#bloomSources-accordion)');
            if (!firstAccordion) {
                return;
            }

            const labels = getLabels(paper);
            const accordion = existing || createSourcesAccordion(paper, firstAccordion, labels);
            if (!accordion) {
                return;
            }

            if (accordion.previousElementSibling !== firstAccordion) {
                firstAccordion.after(accordion);
            }

            const summary = accordion.querySelector('#bloomSources-header');
            const details = accordion.querySelector('#bloomSources-content');
            const group = details?.querySelector('.bloom-source-group');
            const titleNode = summary?.querySelector('.MuiTypography-root, p, span');
            if (titleNode && titleNode.textContent !== labels.category) {
                titleNode.textContent = labels.category;
            }

            if (summary && details) {
                updateExpansionDom(accordion, summary, details);
            }
            if (group) {
                renderSourceOptions(group, data.sources, labels, props.libraryViewSettings?.Filters?.Tags);
            }
        } finally {
            reconciling = false;
        }
    }

    function sync() {
        scheduled = false;
        if (reconciling) {
            return;
        }

        const popover = document.getElementById('filter-popover');
        if (!popover) {
            isExpanded = false;
            const toolbarProps = findToolbarFilterProps();
            if (toolbarProps) {
                loadSources(toolbarProps.parentId, toolbarProps.itemType);
            }
            return;
        }

        const props = findFilterProps();
        if (!props) {
            requestAnimationFrame(scheduleSync);
            return;
        }

        const key = queryKey(props.parentId, props.itemType);
        const cached = cache.get(key);
        if (cached) {
            applyToPopover(popover, props, cached.data);
        }

        if (!cached || Date.now() - cached.at >= CACHE_TTL_MS) {
            loadSources(props.parentId, props.itemType).then(data => {
                const livePopover = document.getElementById('filter-popover');
                const liveProps = findFilterProps();
                if (livePopover && liveProps && data) {
                    applyToPopover(livePopover, liveProps, data);
                }
            });
        }
    }

    function scheduleSync() {
        if (scheduled || reconciling) {
            return;
        }
        scheduled = true;
        requestAnimationFrame(sync);
    }

    const observer = new MutationObserver(() => {
        if (!reconciling) {
            scheduleSync();
        }
    });

    if (document.body) {
        observer.observe(document.body, { childList: true, subtree: true });
        scheduleSync();
    } else {
        document.addEventListener('DOMContentLoaded', () => {
            observer.observe(document.body, { childList: true, subtree: true });
            scheduleSync();
        });
    }
})();
