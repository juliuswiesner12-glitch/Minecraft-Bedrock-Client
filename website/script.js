/*
  Kleine Helfer für den Website-Entwurf. Kein Framework nötig.
*/

// Der Name des Clients steht nur hier. Ändern → überall auf der Seite geändert.
const BRAND = "Kairo Client";

document.querySelectorAll("[data-brand]").forEach((el) => (el.textContent = BRAND));
document.title = `${BRAND} – PvP-Client für Bedrock`;

document.querySelectorAll("[data-year]").forEach((el) => (el.textContent = new Date().getFullYear()));

// Mod-Filter: Alle / Verfügbar / Geplant
const filterButtons = document.querySelectorAll(".filter__btn");
filterButtons.forEach((btn) =>
  btn.addEventListener("click", () => {
    filterButtons.forEach((b) => b.classList.toggle("is-active", b === btn));
    const filter = btn.dataset.filter;
    document.querySelectorAll(".mod").forEach((mod) => {
      mod.classList.toggle("is-hidden", filter !== "all" && mod.dataset.status !== filter);
    });
  })
);

// Download-Button ist ein Platzhalter, bis es einen echten Installer gibt.
document.querySelectorAll("[data-download]").forEach((btn) =>
  btn.addEventListener("click", (e) => {
    if (btn.getAttribute("aria-disabled") === "true") {
      e.preventDefault();
      btn.textContent = "Bald verfügbar – noch kein Installer";
    }
  })
);
