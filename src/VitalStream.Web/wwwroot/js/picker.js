// Search in the type list of the data page. Only the Show button submits. Without script the list and the button do.

export const matches = (name, query) => name.toLowerCase().includes(query.trim().toLowerCase());

/** Hides and unchooses the types the query does not name, opens the groups it finds; returns how many types are left. */
export function filter(groups, query) {
  const searching = query.trim() !== "";
  let left = 0;
  for (const group of groups) {
    let shown = 0;
    for (const type of group.querySelectorAll(".picker-type")) {
      const choice = type.querySelector("input");
      type.hidden = !matches(type.querySelector(".picker-name").textContent, query);
      choice.checked = choice.checked && !type.hidden;
      shown += type.hidden ? 0 : 1;
    }

    group.hidden = shown === 0;
    if (searching) {
      group.open = shown > 0;
    } else {
      group.open = [...group.querySelectorAll(".picker-type")].some((type) => type.querySelector("input").checked);
    }

    left += shown;
  }

  return left;
}

export function start(root) {
  const field = root.querySelector(".picker-search");
  const input = field.querySelector("input");
  const part = (name) => root.querySelector(`[data-part="${name}"]`);
  const groups = [...root.querySelectorAll(".picker-group")];
  const say = () => {
    const choice = root.querySelector('input[name="Type"]:checked');
    part("chosen").textContent = choice
      ? `Chosen: ${choice.closest(".picker-type").querySelector(".picker-name").textContent}. Press Show to see it.`
      : "Nothing chosen yet.";
  };
  field.hidden = false;
  input.addEventListener("input", () => {
    part("none").hidden = filter(groups, input.value) > 0;
    say();
  });
  input.addEventListener("keydown", (event) => {
    if (event.key === "Enter") {
      event.preventDefault();
    }
  });
  root.addEventListener("change", say);
}

const picker = globalThis.document?.querySelector("[data-picker]");
if (picker) {
  start(picker);
}
