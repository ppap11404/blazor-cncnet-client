(() => {
    if (window.veraSettings) return;

    const markers = new WeakMap();
    const replays = new WeakSet();
    const saving = new WeakSet();

    function hideComponents(root) {
        const tab = [...root.querySelectorAll('.set-nav-item')].find(
            item => item.querySelector('.set-nav-ic')?.textContent.trim() === '▣');
        if (!tab) return;
        tab.setAttribute('data-vera-hidden-tab', '');
        if (tab.classList.contains('active'))
            root.querySelector('.set-nav-item:not([data-vera-hidden-tab])')?.click();
    }

    function settingsRoot(target) {
        const root = target.closest('.settings');
        return root?.querySelector('[data-vera-settings]') ? root : null;
    }

    window.veraSettings = {
        attach(marker, dotnet) {
            markers.set(marker, dotnet);
            const root = marker.closest('.settings');
            if (!root) return;
            hideComponents(root);
            // Refresh the initial panel after its localized strings have been loaded by the slot.
            root.querySelector('.set-nav-item.active:not([data-vera-hidden-tab])')?.click();
        }
    };

    new MutationObserver(() => {
        for (const marker of document.querySelectorAll('[data-vera-settings]')) {
            const root = marker.closest('.settings');
            if (root) hideComponents(root);
        }
    }).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });

    // Native settings still use the host's draft handlers. Forward each range step to its change handler.
    document.addEventListener('input', event => {
        if (!(event.target instanceof HTMLInputElement) || event.target.type !== 'range' || !settingsRoot(event.target))
            return;
        if (event.target.id.startsWith('vera-')) return;
        event.target.dispatchEvent(new Event('change', { bubbles: true }));
    }, true);

    // Finish the plugin's draft before letting the regular footer button save native controls and leave the page.
    document.addEventListener('click', async event => {
        const button = event.target instanceof Element ? event.target.closest('.set-bar button.primary') : null;
        if (!button || replays.has(button)) return;
        const root = settingsRoot(button);
        const marker = root?.querySelector('[data-vera-settings]');
        if (!marker) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        if (saving.has(marker)) return;
        const dotnet = markers.get(marker);
        if (!dotnet) {
            window.cncnet?.toast('设置正在初始化，请稍后重试。', 'error');
            return;
        }
        saving.add(marker);
        try {
            const error = await dotnet.invokeMethodAsync('SaveForHost');
            if (error) {
                window.cncnet?.toast(error, 'error');
                return;
            }
            if (button.isConnected) {
                replays.add(button);
                try { button.click(); }
                finally { replays.delete(button); }
            }
        } catch (error) {
            console.error('VERA settings save failed', error);
            window.cncnet?.toast('无法保存游戏设置。', 'error');
        } finally {
            saving.delete(marker);
        }
    }, true);
})();
