import { TYPE_GROUPS } from "../generated/typeGroups.js";

/**
 * True when the server's list puts `type` in a group other than `group`. A type the list does not know passes:
 * a newer server may know more types than this package, and the seal still binds the record to its group.
 */
export function contradicts(type: string, group: string): boolean {
  const listed = Object.hasOwn(TYPE_GROUPS, type) ? TYPE_GROUPS[type] : undefined;
  return listed !== undefined && listed !== group;
}
