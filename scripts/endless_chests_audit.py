"""Translate positions recorded by the historical Endless Chests audits."""

# Zero-based positions in the audited catalogue before the v0.6.5 exclusions.
REMOVED_POSITIONS = {
    "Decorations 1": (33,),
    "Decorations 3": (8, 24, 32, 33, 34),
    "Decorations 4": (11, 18),
    "Decorations 5": (3, 28, 34),
}


def current_slot(groups, group, position):
    removed = REMOVED_POSITIONS.get(group, ())
    assert position not in removed, (group, position)
    return groups["-" + group][position - sum(i < position for i in removed)]
