// Search in the type list of the data page, and showing a type on a click. Without script the list and its Show button do.

export const matches = (name, query) => name.toLowerCase().includes(query.trim().toLowerCase());

/** Hides the types, and the groups left empty, that the query does not name; returns how many are left. */
export function filter(groups, query) {
  let left = 0;
  for (const group of groups) {
    let shown = 0;
    for (const type of group.querySelectorAll(".picker-type")) {
      type.hidden = !matches(type.querySelector(".picker-name").textContent, query);
      shown += type.hidden ? 0 : 1;
    }

    group.hidden = shown === 0;
    left += shown;
  }

  return left;
}

export function start(root) {
  const field = root.querySelector(".picker-search");
  const input = field.querySelector("input");
  const none = root.querySelector('[data-part="none"]');
  const groups = [...root.querySelectorAll(".picker-group")];
  field.hidden = false;
  input.addEventListener("input", () => {
    none.hidden = filter(groups, input.value) > 0;
  });
  input.addEventListener("keydown", (event) => {
    if (event.key === "Enter") {
      event.preventDefault();
    }
  });

  // A press with the pointer shows the type at once. Arrow keys only move between types: detail is 0 for them.
  root.addEventListener("click", (event) => {
    const type = event.target.closest?.(".picker-type");
    if (type && event.detail > 0 && event.target.tagName !== "INPUT") {
      type.querySelector("input").checked = true;
      type.closest("form").requestSubmit(document.getElementById("show-button"));
    }
  });
}

const picker = globalThis.document?.querySelector("[data-picker]");
if (picker) {
  start(picker);
}
