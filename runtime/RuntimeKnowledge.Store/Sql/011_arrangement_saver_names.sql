-- #358: the display name on the latest saver's token, so the view picker can name a person. Null for a save made
-- without one, including every save recorded before this column.
ALTER TABLE workspace_projection.arrangements ADD COLUMN saved_by_name text;
