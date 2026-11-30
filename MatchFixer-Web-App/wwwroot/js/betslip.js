let betSlipConnection = null;


document.addEventListener('DOMContentLoaded', function () {
    if (document.getElementById('betSlipContent')) {
        initializeBetSlip();
        ensureBetSlipSignalR();
    }
});

document.addEventListener('DOMContentLoaded', function () {
     
        const toggleBtn = document.getElementById('betSlipToggle');
        const closeBtn = document.getElementById('closeBetSlip');
        const panel = document.getElementById('betSlipPanel');

        toggleBtn?.addEventListener('click', function () {
            panel.classList.toggle('open');
            this.blur();
        });

        closeBtn?.addEventListener('click', function () {
            panel.classList.remove('open');
        });

        function resolveBetSource(cell) {
            const table = cell.closest(".odds-table");
            if (!table) return cell;
            const columnIndex = Array.from(cell.parentElement.children).indexOf(cell);
            const headerRow = table.querySelector("thead tr");
            const header = headerRow ? headerRow.children[columnIndex] : null;
            return header || cell;
        }

        document.querySelectorAll(".bet-trigger").forEach(el => {
            el.addEventListener("click", () => {
                const source = resolveBetSource(el);
                const matchId = source.dataset.matchId;
                const home = source.dataset.home;
                const away = source.dataset.away;
                const homeLogoUrl = source.dataset.homeLogoUrl;
                const awayLogoUrl = source.dataset.awayLogoUrl;
                const selectedOption = source.dataset.option;
                const startTimeUtc = source.dataset.startTime;
                // Extra markets (card back) carry data-market / data-line; front 1X2 buttons default to MatchResult
                const market = el.dataset.market || source.dataset.market || 'MatchResult';
                const rawLine = el.dataset.line || source.dataset.line || '';
                const line = rawLine !== '' && !isNaN(parseFloat(rawLine)) ? parseFloat(rawLine) : null;

                if (el.disabled || el.classList.contains('disabled')) return;

                const odds = source.dataset.odds ? parseFloat(source.dataset.odds) : null;

                if (matchId && home && away && homeLogoUrl && awayLogoUrl && selectedOption && startTimeUtc &&
                    !isNaN(Date.parse(startTimeUtc)) && odds !== null && !isNaN(odds)) {
                    addToBetSlip(matchId, home, away, homeLogoUrl, awayLogoUrl, selectedOption, odds, startTimeUtc, market, line);
                    updateBadge();
                }
            });
        });
    });

    let betSlip = {
        bets: [],
        amount: 0
};

// ===============================
// SignalR connection for BET SLIP
// ===============================

function ensureBetSlipSignalR() {
    if (typeof signalR === "undefined") return;

    // create connection ONCE
    if (!betSlipConnection) {
        betSlipConnection = new signalR.HubConnectionBuilder()
            .withUrl("/matchEventHub")
            .withAutomaticReconnect()
            .build();

        betSlipConnection.start()
            .then(() => {
                console.log("✅ BetSlip SignalR connected");
                subscribeAllBetSlipEvents();
            })
            .catch(err => console.error("❌ BetSlip SignalR error:", err));

        betSlipConnection.on("MatchPostponed", onBetSlipMatchPostponed);
    }
    // connection already exists → just resubscribe
    else {
        subscribeAllBetSlipEvents();
    }
}


function subscribeAllBetSlipEvents() {
    betSlip.bets.forEach(bet => {
        betSlipConnection.invoke("SubscribeToEvent", bet.matchId);
    });
}

function onBetSlipMatchPostponed(msg) {
    let affected = false;

    betSlip.bets.forEach(bet => {
        if (bet.matchId === msg.matchEventId) {
            bet.isPostponed = true;
            affected = true;
        }
    });

    if (affected) {
        renderBetSlip();
        updateBetStatuses();
    }
}


// Short label for a pick: "Home", "Over 2.5", "BTTS Yes", "DC 1X"
function betPickLabel(bet) {
    switch (bet.market) {
        case 'OverUnderGoals':
            return `${bet.selectedOption} ${Number(bet.line ?? 2.5).toFixed(1)}`;
        case 'BothTeamsToScore':
            return `BTTS ${bet.selectedOption}`;
        case 'DoubleChance':
            return `DC ${bet.selectedOption}`;
        default:
            return bet.selectedOption;
    }
}

async function addToBetSlip(matchId, homeTeam, awayTeam, homeLogoUrl, awayLogoUrl, option, odds, startTimeUtc, market = 'MatchResult', line = null) {
    try {
        //  Fetch effective odds from server
        const response = await fetch(`/BetSlip/GetEffectiveOdds?matchId=${encodeURIComponent(matchId)}&option=${encodeURIComponent(option)}&market=${encodeURIComponent(market)}`);
        if (!response.ok) {
            console.error("Failed to fetch odds:", response.statusText);
            return;
        }

        const data = await response.json(); // { odds: 2.35, boostId: "...", line?: 2.5 }
        const odds = data.odds;
        if (data.line !== undefined && data.line !== null) line = data.line;

        // One pick per match: a new pick replaces whatever was picked on this match (any market)
        const existingBet = betSlip.bets.find(b => b.matchId === matchId);

        if (existingBet) {
            const oldOption = existingBet.selectedOption;

            existingBet.selectedOption = option;
            existingBet.market = market;
            existingBet.selection = market === 'MatchResult' ? null : option;
            existingBet.line = line;
            existingBet.odds = odds;
            existingBet.homeLogoUrl = homeLogoUrl;
            existingBet.awayLogoUrl = awayLogoUrl;
            existingBet.startTimeUtc = startTimeUtc;

            // sync server session
            removeBetFromSession(matchId, oldOption);
            addBetToSession(existingBet);
        } else {
            const betItem = {
                matchId,
                homeTeam,
                awayTeam,
                homeLogoUrl,
                awayLogoUrl,
                selectedOption: option, // ← must match renderBetSlip()
                market,
                selection: market === 'MatchResult' ? null : option,
                line,
                odds,
                startTimeUtc
            };
            console.log(betItem);


            betSlip.bets.push(betItem);
            addBetToSession(betItem);

            // subscribe bet slip to live updates
            ensureBetSlipSignalR();
            await betSlipConnection.invoke("SubscribeToEvent", matchId);
        }

        renderBetSlip();
        updateBetStatuses();
        openBetSlip();
        animateLightning("lightning-flash");
        animateBetSlipBadge();

    } catch (err) {
        console.error("Error adding to bet slip:", err);
    }
}

function animateBetSlipBadge() {
    const btn = document.getElementById('betSlipToggle');
    if (!btn) return;

    btn.classList.remove("animate__animated", "animate__rubberBand");

    void btn.offsetWidth;

    btn.classList.add("animate__animated", "animate__rubberBand");

    btn.addEventListener("animationend", () => {
        btn.classList.remove("animate__animated", "animate__rubberBand");
    }, { once: true });
}
function animateBetSlipBadgeOnRemoval() {
    const btn = document.getElementById('betSlipToggle');
    if (!btn) return;

    btn.classList.remove("animate__animated", "animate__bounceIn");

    void btn.offsetWidth;

    btn.classList.add("animate__animated", "animate__bounceIn");

    btn.addEventListener("animationend", () => {
        btn.classList.remove("animate__animated", "animate__bounceIn");
    }, { once: true });
}
function addBetToSession(betItem) {
    if (!betItem.selectedOption) {
        console.error("SelectedOption is missing!", betItem);
        return; // stop sending invalid payload
    }

    const payload = {
        MatchId: betItem.matchId,
        HomeTeam: betItem.homeTeam,
        AwayTeam: betItem.awayTeam,
        HomeLogoUrl: betItem.homeLogoUrl,
        AwayLogoUrl: betItem.awayLogoUrl,
        SelectedOption: betItem.selectedOption,  // PascalCase
        Market: betItem.market || 'MatchResult',
        Selection: betItem.market && betItem.market !== 'MatchResult' ? betItem.selectedOption : null,
        Line: betItem.line !== undefined && betItem.line !== null && betItem.line !== '' && !isNaN(Number(betItem.line)) ? Number(betItem.line) : null,
        Odds: betItem.odds,
        StartTimeUtc: betItem.KickoffTime
    };

    console.log("Sending payload to server:", payload);

    fetch('/BetSlip/Add', {
        method: 'POST',
        headers: {
            'Content-Type': 'application/json',
            'RequestVerificationToken': getAntiForgeryToken()
        },
        body: JSON.stringify(payload)
    }).then(res => {
        console.log("Server response status:", res.status);
        return res.json().catch(() => null);
    }).then(data => console.log("Server response data:", data))
        .catch(err => console.error("Fetch error adding bet:", err));
}

function renderBetSlip() {
    const container = document.getElementById("betSlipContent");
    const amountContainer = document.getElementById("amountContainer");

    const existingClearBtn = amountContainer.querySelector(".clear-all-bets");
    if (existingClearBtn) existingClearBtn.remove();

    container.innerHTML = "";

    const clearBtn = document.createElement("p");
    clearBtn.className = "clear-all-bets";
    amountContainer.appendChild(clearBtn); 

    if (betSlip.bets.length === 0) {

        const p1 = document.createElement("p");
        p1.classList.add("mt-5");
        p1.textContent = "Your bet slip is empty.";

        const pInline = document.createElement("p");

        const textBefore = document.createTextNode("Go to the  ");

        const link = document.createElement("a");
        link.href = "/events";
        link.className = "btn btn-link events-board-btn";
        link.textContent = "Events Board";

        const textAfter = document.createTextNode("   to bet on an event.");

        pInline.appendChild(textBefore);
        pInline.appendChild(link);
        pInline.appendChild(textAfter);

        container.appendChild(p1);
        container.appendChild(pInline);


        const emptyOddsEl = document.getElementById("totalOdds");
        emptyOddsEl.textContent = "0.00";
        emptyOddsEl.dataset.odds = "0";
        emptyOddsEl.classList.remove("slip-multi-boosted");
        document.getElementById("potentialReturn").innerText = "0.00";

        clearBtn.textContent = "Add a bet to submit";
        clearBtn.style.cursor = "default";
        clearBtn.style.color = "white"; 
        clearBtn.classList.add('add-bet-to-submit');
        clearBtn.onclick = null;

        if (window.refreshMultiBoostCards) window.refreshMultiBoostCards([]);
        return;
    }

    if (betSlip.bets.length > 0) {
        clearBtn.textContent = "Remove all bets";
        clearBtn.style.cursor = "pointer";
        clearBtn.style.color = "#dc3545"; 
        clearBtn.onclick = async () => {
            await clearAllBetsFromSession();
            betSlip.bets = [];
            updateBadge();
            animateBetSlipBadgeOnRemoval();
            animateLightning("lightning-fade");
            renderBetSlip();
        };

    } else {
        clearBtn.textContent = "Add a bet to submit";
        clearBtn.style.cursor = "default";
        clearBtn.style.color = "white"; 
        clearBtn.classList.add('add-bet-to-submit');
        clearBtn.onclick = null; 
    }

    let totalOdds = 1;
    const slipIsMulti = betSlip.bets.length >= 2;

    betSlip.bets.forEach((bet, index) => {
        // Effective leg odds: grown by the accumulator boost only while this is a 2+ leg multi.
        const legEff = window.legEffectiveOdds(bet, slipIsMulti);
        const legOdds = legEff.odds;
        const multiBoosted = legEff.boost > 0;
        // A single-leg boost on an extra market (e.g. Double Chance 12) is already baked into
        // bet.odds — detect it from the card so the slip can show the leg as boosted too.
        const marketBoosted = window.legHasMarketBoost(bet);
        const legBoosted = multiBoosted || marketBoosted;
        totalOdds *= legOdds;

        const item = document.createElement("div");
        item.classList.add("border", "rounded", "p-2", "mb-2");

        const wrapper = document.createElement("div");
        wrapper.classList.add("d-flex", "justify-content-around", "align-items-center");
        wrapper.style.marginTop = "0.2em";

        const left = document.createElement("div");
        left.classList.add("flex-grow", "align-items-center");

        // Team Logos
        const teamsDiv = document.createElement("div");
        teamsDiv.classList.add("flex", "items-center", "mb-2", "mt-2", "text-white");

        const homeLogo = document.createElement("img");
        homeLogo.src = bet.homeLogoUrl;
        homeLogo.alt = `${bet.homeTeam} Logo`;
        homeLogo.title = `${bet.homeTeam}`;
        homeLogo.classList.add("rounded-full", "mr-4", "object-cover");
        homeLogo.style.width = "auto";
        homeLogo.style.height = "50px";
        homeLogo.style.marginLeft = "0.2em";

        const versus = document.createElement("img");
        versus.src = "/images/live-events/versus.png";
        versus.alt = `VS`;
        versus.style.width = "auto";
        versus.style.height = "25px";
        versus.style.margin = "1em";
        versus.classList.add("img-fluid", "mb-2");

        const awayLogo = document.createElement("img");
        awayLogo.src = bet.awayLogoUrl;
        awayLogo.alt = `${bet.awayTeam} Logo`;
        awayLogo.title = `${bet.awayTeam}`;
        awayLogo.classList.add("rounded-full", "ml-2", "object-cover");
        awayLogo.style.width = "auto";
        awayLogo.style.height = "50px";

        teamsDiv.appendChild(homeLogo);
        teamsDiv.appendChild(versus);
        teamsDiv.appendChild(awayLogo);

        const br = document.createElement("br");
        const pick = document.createElement("span");
        pick.textContent = betPickLabel(bet);

        if (bet.selectedOption === "Home"){
            pick.classList.add("pill-brand-blue");
        } else if (bet.selectedOption === "Draw"){
            pick.classList.add("pill-brand-yellow");
        } else if (bet.selectedOption === "Away") {
            pick.classList.add("pill-brand-green");
        } else {
            pick.classList.add("pill-brand-market");
        }

        const pickText = document.createElement('p');
        pickText.textContent = "You bet on:";
        pickText.classList.add("text-center");
        pickText.style.marginBottom = "0em";
        pickText.style.fontSize = "0.85em";

        left.appendChild(teamsDiv);
        left.appendChild(br);

        const pickContainer = document.createElement("div");
        pickContainer.classList.add("flex", "items-center");
        pickContainer.appendChild(pickText);
        pickContainer.appendChild(pick);
        pickContainer.style.marginTop = "-1.2em";

        const right = document.createElement("div");
        right.classList.add("text-end");
        right.id = 'odds-multiplier';

        const oddsLabel = document.createElement("strong");
        oddsLabel.textContent = `${legOdds.toFixed(2)}x`;
        if (legBoosted) oddsLabel.classList.add("leg-multi-boosted");

        const oddsLightning = document.createElement('i');
        oddsLightning.classList.add('bi', 'bi-lightning-charge-fill', 'lightning-icon');
        oddsLightning.style.color = legBoosted ? '#a970ff' : '#ffd300';
        oddsLightning.style.textShadow = '0px 2px 2px black';

        const removeBtn = document.createElement("button");
        removeBtn.type = "button";
        removeBtn.classList.add("btn", "btn-sm", "mt-1", "no-feedback");
        removeBtn.id = 'remove-bet-button';

        // Tooltip wrapper
        const removeBtnSpan = document.createElement('span');
        removeBtnSpan.classList.add('custom-event-tooltip-wrapper');

        // Trash icon
        const removeIconElement = document.createElement('i');
        removeIconElement.classList.add('bi', 'bi-x-circle-fill');

        // Tooltip text
        const customTooltipSpan = document.createElement('span');
        customTooltipSpan.classList.add('custom-event-tooltip');
        customTooltipSpan.textContent = "Remove this pick";

        item.classList.add("bet-item", "border", "rounded", "p-2", "mb-2");
        item.dataset.startTime = bet.startTimeUtc;
        item.dataset.matchId = bet.matchId;
        item.dataset.option = bet.selectedOption;
        item.dataset.market = bet.market || 'MatchResult';
        item.dataset.line = bet.line ?? '';
        item.dataset.isPostponed = bet.isPostponed === true ? "true" : "false";


        removeBtnSpan.appendChild(removeIconElement);
        removeBtnSpan.appendChild(customTooltipSpan);
        removeBtn.appendChild(removeBtnSpan);

        removeBtn.addEventListener("click", () => removeBet(bet.matchId, bet.selectedOption));

        right.appendChild(oddsLightning);
        right.appendChild(oddsLabel);
        right.appendChild(document.createElement("br"));
        right.appendChild(removeBtn);

        const statusBadge = document.createElement("span");
        statusBadge.classList.add("badge", "status-badge", "bg-secondary");
        statusBadge.textContent = "";

        const oddsChangeBadge = document.createElement("span");
        oddsChangeBadge.classList.add("badge", "odds-change-badge", "bg-secondary");
        oddsChangeBadge.textContent = "";

        const matchId = bet.matchId;
        const option = bet.selectedOption;

        const state = localStorage.getItem(`oddsDir_${matchId}_${option}`);
        if (state) {
            renderArrow(oddsChangeBadge, state === 'up');
        }

        right.appendChild(statusBadge);
        right.appendChild(oddsChangeBadge);

        wrapper.appendChild(left);
        wrapper.appendChild(right);
        item.appendChild(wrapper);
        item.appendChild(pickContainer);

        const hiddenInputs = document.createElement("div");

        const input1 = document.createElement("input");
        input1.type = "hidden";
        input1.name = `Bets[${index}].MatchId`;
        input1.value = bet.matchId;

        const input2 = document.createElement("input");
        input2.type = "hidden";
        input2.name = `Bets[${index}].SelectedOption`;
        input2.value = bet.selectedOption;

        const input3 = document.createElement("input");
        input3.type = "hidden";
        input3.name = `Bets[${index}].Odds`;
        input3.value = bet.odds;

        const input4 = document.createElement("input");
        input4.type = "hidden";
        input4.name = `Bets[${index}].Market`;
        input4.value = bet.market || 'MatchResult';

        const input5 = document.createElement("input");
        input5.type = "hidden";
        input5.name = `Bets[${index}].Selection`;
        input5.value = bet.market && bet.market !== 'MatchResult' ? bet.selectedOption : '';

        hiddenInputs.appendChild(input1);
        hiddenInputs.appendChild(input2);
        hiddenInputs.appendChild(input3);
        hiddenInputs.appendChild(input4);
        hiddenInputs.appendChild(input5);

        item.appendChild(hiddenInputs);

        container.appendChild(item);
    });

    // One source of truth for the slip total (product of each leg's effective odds).
    const slipMatchIds = betSlip.bets.map(b => b.matchId);
    window.renderSlipTotalOdds();

    // Switch qualifying cards' odds between base and boosted based on the current slip.
    if (window.refreshMultiBoostCards) window.refreshMultiBoostCards(slipMatchIds);

    updatePotentialReturn();
    updateBetStatuses();
    updateBadge();
    refreshSlipLimits();
}

// ===============================
// Slip limits (admin Limits page): max stake / max win for the slip being built.
// The server checks them again when the slip is placed.
// ===============================
let slipLimitsTimer = null;
let slipMaxStake = null;

function refreshSlipLimits() {
    clearTimeout(slipLimitsTimer);
    slipLimitsTimer = setTimeout(fetchSlipLimits, 250);
}

async function fetchSlipLimits() {
    const box = document.getElementById("slipLimits");
    if (!box) return;

    if (!betSlip.bets.length) {
        slipMaxStake = null;
        box.classList.add("d-none");
        checkStakeAgainstLimit();
        return;
    }

    const totalOdds = betSlip.bets.reduce((acc, b) => acc * Number(b.odds || 1), 1);

    try {
        const res = await fetch('/BetSlip/Limits', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                Legs: betSlip.bets.map(b => ({
                    MatchId: b.matchId,
                    Market: b.market || 'MatchResult',
                    // Extra-market legs send their selection code so the server can match the
                    // boost that targets this exact pick (e.g. Double Chance "12").
                    Selection: (b.market && b.market !== 'MatchResult') ? b.selectedOption : null
                })),
                TotalOdds: totalOdds
            })
        });
        if (!res.ok) return;

        const data = await res.json();
        slipMaxStake = data.effectiveMaxStake ?? null;

        const parts = [];
        if (data.promoMaxStake != null) {
            // a promo (odds boost) on the slip overrides the normal limits
            parts.push(`<i class="ri-fire-fill"></i> Promo max stake <strong>€${Number(data.promoMaxStake).toFixed(2)}</strong>`);
        } else {
            if (data.effectiveMaxStake != null) parts.push(`Max stake <strong>€${Number(data.effectiveMaxStake).toFixed(2)}</strong>`);
            if (data.maxWin != null) parts.push(`Max win <strong>€${Number(data.maxWin).toFixed(2)}</strong>`);
        }

        box.innerHTML = parts.join(' · ');
        box.classList.toggle("d-none", parts.length === 0);
        checkStakeAgainstLimit();
    } catch (err) {
        console.error("Failed to load slip limits", err);
    }
}

function checkStakeAgainstLimit() {
    const box = document.getElementById("slipLimits");
    const btn = document.getElementById("placeBetBtn");
    const amount = parseFloat(document.getElementById("betAmount")?.value || "0");
    const over = slipMaxStake != null && amount > slipMaxStake;

    box?.classList.toggle("slip-limits-over", over);

    if (!btn) return;
    if (over) {
        btn.disabled = true;
        btn.dataset.limitBlocked = "true";
        btn.title = `Lower your stake to €${Number(slipMaxStake).toFixed(2)} or less`;
    } else if (btn.dataset.limitBlocked === "true") {
        // only undo what this check did
        btn.disabled = false;
        delete btn.dataset.limitBlocked;
        btn.removeAttribute("title");
    }
}
function removeBet(matchId, selectedOption) {
    // Remove locally
    betSlip.bets = betSlip.bets.filter(b => !(b.matchId === matchId && b.selectedOption === selectedOption));

    updateBadge();
    animateBetSlipBadgeOnRemoval();

    // Remove from session server-side
    removeBetFromSession(matchId, selectedOption);

    animateLightning("lightning-fade");
    renderBetSlip();
}

async function clearAllBetsFromSession() {

    const token = getAntiForgeryToken();

    const response = await fetch('/BetSlip/RemoveAll', {
        method: 'POST',
        credentials: 'include',
        headers: {
            'Content-Type': 'application/json',
            'RequestVerificationToken': token
        }
    });
}
function removeBetFromSession(matchId, selectedOption) {

    const token = getAntiForgeryToken();

    fetch('/BetSlip/Remove', {
        method: 'POST',
        credentials: 'include',
        headers: {
            'Content-Type': 'application/json',
            'RequestVerificationToken': token
        },
        body: JSON.stringify({ MatchId: matchId, SelectedOption: selectedOption })
    });
}
// Effective odds for one leg: its base odds + the accumulator boost, but only while the slip
// is a 2+ leg multi (a single leg is never boosted).
window.legEffectiveOdds = function (bet, isMulti) {
    let lb = 0;
    if (isMulti) {
        const card = document.querySelector('.event-card[data-match-id="' + bet.matchId + '"]');
        const val = card ? (parseFloat(card.dataset.multiBoost || "0") || 0) : 0;
        if (val > 0) {
            // The multi boost only grows legs the promo actually targets — its market,
            // and its pick when one is set. Mirrors the server-side placement logic.
            const boostMarket = (card.dataset.multiBoostMarket || "MatchResult");
            const boostPick   = (card.dataset.multiBoostPick || "");
            const legMarket   = (bet.market || "MatchResult");
            const marketOk = legMarket === boostMarket;
            const pickOk   = !boostPick || bet.selectedOption === boostPick;
            if (marketOk && pickOk) lb = val;
        }
    }
    return { odds: Number(bet.odds || 1) + lb, boost: lb };
};

// True when this leg is an extra-market selection with an active single-leg boost (read from
// the event card), so the slip can render it as boosted. The boost is already in bet.odds.
window.legHasMarketBoost = function (bet) {
    if (!bet || !bet.market || bet.market === 'MatchResult') return false;
    const card = document.querySelector('.event-card[data-match-id="' + bet.matchId + '"]');
    if (!card || !card.dataset.marketBoostMap) return false;
    try {
        const map = JSON.parse(card.dataset.marketBoostMap);
        return !!(map && map[bet.selectedOption] != null && Number(map[bet.selectedOption]) > 0);
    } catch (e) { return false; }
};

// Slip total = product of each leg's EFFECTIVE odds (boost grows the matching leg, so the combined
// is just the natural product). Returns { product, boosted }.
window.computeSlipProduct = function () {
    const bets = (typeof betSlip !== "undefined" && betSlip.bets) ? betSlip.bets : [];
    const multi = bets.length >= 2;
    let product = 1, boosted = false;
    bets.forEach(function (bet) {
        const e = window.legEffectiveOdds(bet, multi);
        if (e.boost > 0) boosted = true;
        product *= e.odds;
    });
    return { product: product, boosted: boosted };
};

// Single source of truth for the slip-total display: just the (effective) number, purple when boosted.
window.renderSlipTotalOdds = function () {
    const el = document.getElementById("totalOdds");
    if (!el) return false;

    const r = window.computeSlipProduct();
    el.dataset.odds = r.product.toFixed(2);     // payout reads this
    el.textContent = r.product.toFixed(2);
    el.classList.toggle("slip-multi-boosted", r.boosted);

    const icon = document.querySelector(".lightning-icon-all-odds");
    if (icon) icon.classList.toggle("lightning-purple", r.boosted);

    const xEl = el.nextElementSibling; // the trailing "x"
    if (xEl) xEl.classList.toggle("multi-x-purple", r.boosted);

    return r.boosted;
};

function updatePotentialReturn() {
    const amount = parseFloat(document.getElementById("betAmount").value || "0");
    const oddsEl = document.getElementById("totalOdds");
    const totalOdds = parseFloat(oddsEl.dataset.odds || oddsEl.innerText || "0");
    const potential = (amount * totalOdds).toFixed(2);
    document.getElementById("potentialReturn").innerText = potential;
    checkStakeAgainstLimit();
}
function updateBadge() {
    const betSlipBadge = document.getElementById('betCountBadge');
    const betSlipBadgeContainer = document.getElementById('betSlipToggle');

    if (!betSlipBadge) return;

    const hasBets = betSlip.bets.length > 0;
    betSlipBadge.textContent = betSlip.bets.length.toString();

    if (hasBets) {
        betSlipBadge.style.display = "inline-block";
        betSlipBadgeContainer.classList.add("animate__animated", "animate__rubberBand");

    } else {
        betSlipBadge.style.display = "none";
        betSlipBadgeContainer.classList.remove("animate__animated", "animate__rubberBand");
    }
}
function openBetSlip() {
    const panel = document.getElementById("betSlipPanel");
    panel?.classList.add("open");
    panel?.classList.remove("d-none");
}
function closeBetSlip() {
    const panel = document.getElementById("betSlipPanel");
    panel?.classList.remove("open");
    panel?.classList.add("d-none");
}

document.getElementById("closeBetSlip")?.addEventListener("click", closeBetSlip);
function changeBetAmount(button, delta) {
    const input = button.parentElement.querySelector('input');
    const value = parseInt(input.value || '0', 10);
    const newValue = Math.max(0, value + delta);
    input.value = newValue;
    updatePotentialReturn();
}
function animateLightning(effectClass) {
    const lightningIcon = document.querySelector(".lightning-icon-all-odds");
    if (lightningIcon) {
        lightningIcon.classList.add(effectClass);
        lightningIcon.addEventListener("animationend", function handler() {
            lightningIcon.classList.remove(effectClass);
            lightningIcon.removeEventListener("animationend", handler);
        });
    }
}
function initializeBetSlip() {
    fetch('/BetSlip/Get')
        .then(response => response.json())
        .then(data => {
            if (data && data.bets) {
                betSlip = data;
                updateBadge();
                renderBetSlip();
                ensureBetSlipSignalR();
            }
        })
        .catch(err => console.error("Failed to load bet slip:", err));
}
function getAntiForgeryToken() {
    const input = document.querySelector('input[name="__RequestVerificationToken"]');
    return input ? input.value : null;
}

function updateBetStatuses() {
    const nowUtc = Date.now(); // UTC

    document.querySelectorAll('.bet-item').forEach(item => {

        const statusBadge = item.querySelector('.status-badge');
        const removeBtn = item.querySelector('#remove-bet-button');
        if (!statusBadge || !removeBtn) return;

        const isPostponed = item.dataset.isPostponed === "true";

        // POSTPONED
        if (isPostponed) {
            statusBadge.textContent = "Postponed";
            statusBadge.className =
                "badge status-badge bg-secondary animate__animated animate__fadeIn";

            removeBtn.classList.remove('animate__pulse', 'animate__infinite');

            return; 
        }

        // Normal time-based logic
        let startTimeStr = item.dataset.startTime;
        if (!startTimeStr) return;

        if (!startTimeStr.endsWith('Z')) startTimeStr += 'Z';

        const startTimeUtc = Date.parse(startTimeStr);
        if (Number.isNaN(startTimeUtc)) return;

        if (nowUtc >= startTimeUtc) {

            statusBadge.textContent = 'Started';
            statusBadge.className =
                'badge status-badge bg-danger animate__animated animate__headShake animate__slower animate__infinite';

            statusBadge.style.position = 'absolute';
            statusBadge.style.left = '0.4em';
            statusBadge.style.bottom = '0.4em';
            statusBadge.style.whiteSpace = 'nowrap';

            removeBtn.disabled = false;
            removeBtn.classList.add('animate__animated', 'animate__pulse', 'animate__infinite');
            removeBtn.style.color = "rgba(220, 53, 69)";

            const tooltip = removeBtn.querySelector('.custom-event-tooltip');
            if (tooltip) {
                tooltip.style.visibility = "visible";
                tooltip.style.opacity = "1";
                tooltip.style.backgroundColor = "rgba(220, 53, 69)";
                tooltip.classList.add("animate__animated", "animate__fadeIn");
            }

        } else {
            const diffMs = startTimeUtc - nowUtc;
            const diffMinutes = Math.ceil(diffMs / 60000);

            if (diffMinutes < 60) {
                statusBadge.className = 'badge status-badge bg-danger event-countdown';
                statusBadge.textContent = `Starts in ${diffMinutes}m`;
            } else if (diffMinutes >= 1440) {
                const diffDays = Math.ceil(diffMinutes / 1440);
                statusBadge.className = 'badge status-badge bg-warning event-countdown';
                statusBadge.textContent = `Starts in ${diffDays}d`;
            } else {
                const diffHours = Math.ceil(diffMinutes / 60);
                statusBadge.className = 'badge status-badge bg-warning event-countdown';
                statusBadge.textContent = `Starts in ${diffHours}h`;
            }

            removeBtn.disabled = false;
        }
    });
}

// Run every 3 seconds
setInterval(updateBetStatuses, 3000);