from datetime import UTC, date, datetime, timedelta

from alerta_analysis import events


def _scene(sid, day, orbit=10, state="descending"):
    return events.SarScene(sid, datetime(2026, 10, day, 9, 42, tzinfo=UTC), state, orbit)


def _hourly(rain_by_hour):
    start = datetime(2026, 10, 1, tzinfo=UTC)
    return [(start + timedelta(hours=h), rain_by_hour.get(h, 0.0)) for h in range(31 * 24)]


def test_accumulation_counts_only_the_window_before_acquisition():
    t = datetime(2026, 10, 2, 9, tzinfo=UTC)
    hourly = _hourly({8: 5.0, 24 + 8: 2.0, 24 + 9: 50.0})  # la hora 09 es posterior a la escena
    assert events.accumulated_rain(hourly, t, hours=24) == 2.0
    assert events.accumulated_rain(hourly, t, hours=48) == 7.0


def test_select_event_picks_wettest_post_and_dry_same_orbit_pre():
    scenes = [_scene("a", 4), _scene("b", 10), _scene("c", 16), _scene("x", 15, orbit=83)]
    rain = {(15 - 1) * 24 + 3: 30.0, (16 - 1) * 24 + 2: 12.0}  # lluvia antes de c (y de x)
    sel = events.select_rain_event(scenes, _hourly(rain), min_post_mm=10.0, max_pre_mm=1.0)
    assert sel is not None
    assert (sel.pre.scene_id, sel.post.scene_id) == ("b", "c")
    assert sel.post_rain_24h_mm == 12.0
    assert sel.pre_rain_24h_mm == 0.0


def test_select_event_returns_none_without_enough_rain():
    scenes = [_scene("a", 4), _scene("b", 10)]
    assert events.select_rain_event(scenes, _hourly({}), min_post_mm=10.0, max_pre_mm=1.0) is None


def test_select_event_skips_post_without_dry_pre():
    scenes = [_scene("a", 4), _scene("b", 10)]
    rain = {9 * 24 + 1: 20.0, 3 * 24 + 1: 20.0}  # ambas escenas con lluvia previa
    assert events.select_rain_event(scenes, _hourly(rain), min_post_mm=10.0, max_pre_mm=1.0) is None


def test_latest_pair_uses_two_most_recent_same_geometry_scenes():
    scenes = [_scene("a", 4), _scene("b", 10), _scene("z", 12, orbit=83), _scene("c", 16)]
    pre, post = events.latest_pair(scenes)
    assert (pre.scene_id, post.scene_id) == ("b", "c")


def test_default_dry_season_uses_last_complete_june_to_september():
    assert events.default_dry_season(date(2026, 12, 9)) == (date(2026, 6, 1), date(2026, 9, 30))
    assert events.default_dry_season(date(2026, 8, 1)) == (date(2025, 6, 1), date(2025, 9, 30))


def test_select_event_ignores_scenes_without_complete_rain_data():
    scenes = [_scene("a", 4), _scene("b", 10), _scene("c", 16)]
    hourly = [(t, mm) for t, mm in _hourly({(16 - 1) * 24 + 2: 30.0}) if not (t.day == 10 and t.hour == 5)]
    sel = events.select_rain_event(scenes, hourly, min_post_mm=10.0, max_pre_mm=1.0)
    # "b" pierde una hora: no cuenta como seca, el par pasa a ser a -> c.
    assert (sel.pre.scene_id, sel.post.scene_id) == ("a", "c")


def test_run_status_is_demo_unless_team_gives_dates():
    assert events.run_status("auto") == events.LABEL_DEMO == "demostración técnica de la cadena, no evento validado"
    assert events.run_status("demo") == events.LABEL_DEMO
    assert events.run_status("dates") == events.LABEL_USER_DATES
