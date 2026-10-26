document.addEventListener("DOMContentLoaded", () => {
    const root = document.querySelector("[data-post-sections]");
    if (!root) {
        return;
    }

    const list = root.querySelector("[data-post-section-list]");
    const template = root.querySelector("[data-post-section-template]");
    const addButton = root.querySelector("[data-add-section]");
    const form = root.closest("form");
    if (!list || !template || !addButton) {
        return;
    }

    const sectionLimit = Number(root.dataset.sectionLimit) || 10;

    const reindex = () => {
        const sections = [...list.querySelectorAll("[data-post-section]")];
        sections.forEach((section, index) => {
            const label = section.querySelector("[data-section-label]");
            if (label) {
                label.textContent = `Section ${index + 1}`;
            }

            section.querySelectorAll("[name]").forEach((field) => {
                field.name = field.name.replace(
                    /Sections\[\d+\]/,
                    `Sections[${index}]`);
            });
            section.querySelectorAll("[id]").forEach((field) => {
                field.id = field.id.replace(
                    /Sections_\d+__/,
                    `Sections_${index}__`);
            });
            section.querySelectorAll("label[for]").forEach((labelElement) => {
                const target = labelElement.getAttribute("for");
                if (!target) {
                    return;
                }

                labelElement.setAttribute(
                    "for",
                    target.replace(/Sections_\d+__/, `Sections_${index}__`));
            });
            section.querySelectorAll("[data-valmsg-for]").forEach((message) => {
                const target = message.getAttribute("data-valmsg-for");
                if (!target) {
                    return;
                }

                message.setAttribute(
                    "data-valmsg-for",
                    target.replace(/Sections\[\d+\]/, `Sections[${index}]`));
            });

            const moveUp = section.querySelector("[data-move-up]");
            const moveDown = section.querySelector("[data-move-down]");
            if (moveUp) {
                moveUp.disabled = index === 0;
            }
            if (moveDown) {
                moveDown.disabled = index === sections.length - 1;
            }
        });

        addButton.disabled = sections.length >= sectionLimit;
    };

    const move = (section, direction) => {
        const sibling = direction < 0
            ? section.previousElementSibling
            : section.nextElementSibling;
        if (!sibling || !sibling.matches("[data-post-section]")) {
            return;
        }

        if (direction < 0) {
            list.insertBefore(section, sibling);
        } else {
            list.insertBefore(sibling, section);
        }

        reindex();
    };

    list.addEventListener("click", (event) => {
        const button = event.target.closest("button");
        if (!button || !list.contains(button)) {
            return;
        }

        const section = button.closest("[data-post-section]");
        if (!section) {
            return;
        }

        if (button.hasAttribute("data-move-up")) {
            move(section, -1);
        } else if (button.hasAttribute("data-move-down")) {
            move(section, 1);
        } else if (button.hasAttribute("data-remove-section")) {
            section.remove();
            reindex();
        }
    });

    addButton.addEventListener("click", () => {
        const count = list.querySelectorAll("[data-post-section]").length;
        if (count >= sectionLimit) {
            return;
        }

        list.appendChild(template.content.cloneNode(true));
        reindex();
    });

    form?.addEventListener("submit", () => {
        reindex();
    });

    reindex();
});
