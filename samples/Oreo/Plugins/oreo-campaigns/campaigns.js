// Use the WebView's top layer. Client themes animate and clip the mission
// list, so a positioned overlay inside the aside would inherit its bounds.
(() => {
    "use strict";
    window.oreoCampaigns = {
        open(id) {
            const sheet = document.getElementById(id);
            if (!(sheet instanceof HTMLDialogElement) || sheet.open) return;
            sheet.addEventListener("cancel", e => {
                e.preventDefault();
                if (sheet.dataset.playing === "yes") return;
                (sheet.querySelector("#oc-cancel") || sheet.querySelector("#oc-classic"))?.click();
            });
            sheet.showModal();
            sheet.focus({preventScroll:true});
        },
        close(id) { document.getElementById(id)?.close(); }
    };
})();
