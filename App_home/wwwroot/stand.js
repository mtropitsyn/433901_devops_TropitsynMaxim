const ui = Object.fromEntries(
    ["scenario", "connect", "run", "reset", "feedback", "status-chip", "protocol",
        "protocol-text", "events", "refresh", "journal-error"].map(id => [id, document.getElementById(id)])
);
const stages = [...document.querySelectorAll(".stage-state")];
const clock = new Intl.DateTimeFormat("ru-RU", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
let state = "idle";
let busy = false;

const stagesByState = {
    idle: [["Ожидает", ""], ["Ожидает", ""], ["Ожидает", ""]],
    ready: [["Выполнено", "passed"], ["Ожидает", ""], ["Ожидает", ""]],
    passed: [["Выполнено", "passed"], ["Выполнено", "passed"], ["Выполнено", "passed"]],
    failed: [["Выполнено", "passed"], ["Ошибка", "failed"], ["Пропущено", ""]],
};

function buttons() {
    ui.connect.disabled = busy || state !== "idle";
    ui.run.disabled = busy || state === "idle";
    ui.reset.disabled = busy || state === "idle";
    ui.scenario.disabled = busy;
}

function show(entry) {
    state = entry.state;
    ui["status-chip"].textContent = entry.status;
    ui["status-chip"].dataset.state = state;
    ui.feedback.textContent = entry.message;
    const finished = state === "passed" || state === "failed";
    ui.protocol.dataset.state = finished ? state : "idle";
    ui["protocol-text"].textContent = finished ? entry.status : "Проверка ещё не запущена";
    stagesByState[state].forEach(([label, code], index) => {
        stages[index].textContent = label;
        stages[index].dataset.state = code;
    });
    buttons();
}

function showJournal(entries) {
    if (!entries.length) {
        const row = document.createElement("tr");
        const cell = row.insertCell();
        cell.colSpan = 4;
        cell.className = "empty";
        cell.textContent = "Событий пока нет.";
        ui.events.replaceChildren(row);
        return;
    }

    ui.events.replaceChildren(...entries.map(entry => {
        const row = document.createElement("tr");
        [clock.format(new Date(entry.at)), entry.action, entry.status, entry.message]
            .forEach(value => { row.insertCell().textContent = value; });
        return row;
    }));
}

async function refresh(expectedId) {
    try {
        for (let attempt = 0; attempt < 8; attempt++) {
            const response = await fetch("/api/events", { cache: "no-store" });
            if (!response.ok) throw new Error();
            const entries = await response.json();
            showJournal(entries);
            ui["journal-error"].hidden = true;
            if (!expectedId || entries.some(entry => entry.id === expectedId)) return;
            await new Promise(resolve => setTimeout(resolve, 600));
        }
    } catch {
        ui["journal-error"].hidden = false;
    }
}

async function act(action) {
    busy = true;
    buttons();
    try {
        const response = await fetch("/api/actions/" + action, { method: "POST" });
        if (!response.ok) throw new Error();
        const entry = await response.json();
        show(entry);
        await refresh(entry.id);
    } catch {
        ui.feedback.textContent = "Команда не выполнена. Повтори попытку.";
    } finally {
        busy = false;
        buttons();
    }
}

ui.connect.addEventListener("click", () => act("connect"));
ui.run.addEventListener("click", () => act(ui.scenario.value));
ui.reset.addEventListener("click", () => act("reset"));
ui.refresh.addEventListener("click", () => refresh());
refresh();
