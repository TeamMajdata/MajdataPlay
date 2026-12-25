require "minitest/autorun"
require "yaml"
require_relative "../../../CI/fastlane/testflight_release"

class TestFlightReleaseTest < Minitest::Test
  NOW = Time.iso8601("2026-12-01T10:00:00+11:00")
  VERSION = "2.1.3"
  COMMIT = { commit_hash: "0a32b19b4f38bd378bb8a77e1698a72d1c319f3b", message: "修复判定时序" }.freeze
  Version = Struct.new(:version)

  Build = Struct.new(:uploaded_date, :pre_release_version, :uses_non_exempt_encryption,
                     :build_beta_detail, :expired, keyword_init: true) do
    def version
      "6241"
    end

    def expire!
      raise "already expired" if expired
      self.expired = true
    end

    def missing_export_compliance?
      build_beta_detail == :missing
    end

    def update(attributes:)
      self.uses_non_exempt_encryption = attributes.fetch(:uses_non_exempt_encryption)
    end
  end

  App = Struct.new(:builds) do
    def get_builds(filter:, includes:, limit:)
      raise "unscoped build query" unless filter == { expired: "false", "preReleaseVersion.platform" => "IOS" }
      raise "missing build details" unless includes == "preReleaseVersion,buildBetaDetail"
      builds.reject(&:expired)
    end
  end

  def test_cutoff_across_versions_and_idempotent_compliance_repair
    cutoff = NOW - 7 * 86_400
    old = Build.new(uploaded_date: (cutoff - 1).utc.iso8601, pre_release_version: Version.new("2.1.2"))
    boundary = Build.new(uploaded_date: cutoff.getlocal("-08:00").iso8601)
    missing = Build.new(uploaded_date: NOW.iso8601, pre_release_version: Version.new(VERSION), build_beta_detail: :missing)
    declared = missing.dup
    declared.uses_non_exempt_encryption = true
    other_release = missing.dup
    other_release.pre_release_version = Version.new("2.1.2")
    processing = missing.dup
    processing.build_beta_detail = nil
    expired = missing.dup
    expired.expired = true
    app = App.new([boundary, old, missing, declared, other_release, processing, expired])

    capture_io { 2.times { TestFlightRelease.maintain_builds(app, VERSION, now: NOW) } }
    assert old.expired
    refute boundary.expired
    refute missing.expired
    assert_equal false, missing.uses_non_exempt_encryption
    assert_equal true, declared.uses_non_exempt_encryption
    [other_release, processing, expired].each { |build| assert_nil build.uses_non_exempt_encryption }
  end

  def test_a_failed_update_is_reported_after_processing_other_builds
    old = Build.new(uploaded_date: (NOW - 8 * 86_400).iso8601)
    failing = old.dup
    def failing.expire!
      raise "Apple rejected the request"
    end

    error = assert_raises(RuntimeError) do
      capture_io { TestFlightRelease.maintain_builds(App.new([failing, old]), VERSION, now: NOW) }
    end
    assert_includes error.message, "Apple rejected the request"
    assert old.expired
  end

  def test_publication_is_independent_and_only_maintains_after_transfer
    workflow = YAML.safe_load(File.read(File.expand_path("../../../../.github/workflows/main.yml", __dir__)), aliases: true)
    jobs = workflow.fetch("jobs")
    job = jobs.fetch("publish-testflight")
    refute_includes jobs.fetch("publish-nightly").fetch("needs"), "publish-testflight"
    assert_equal "build-apple", job.fetch("needs")
    assert_includes job.fetch("if"), "github.event_name == 'push'"
    assert_includes job.fetch("if"), "!startsWith(github.ref, 'refs/tags/')"
    transfer, maintenance, distribution = job.fetch("steps").last(3)
    assert_equal "transfer", transfer.fetch("id")
    refute transfer["continue-on-error"]
    assert_includes maintenance.fetch("run"), "fastlane ios maintain"
    assert_nil maintenance["if"]  # Default success() skips expiry when an upload fails.
    assert_includes distribution.fetch("if"), "steps.transfer.outcome == 'success'"
  end

  def test_app_version_does_not_override_the_bundler_version
    workflow = File.read(File.expand_path("../../../../.github/workflows/main.yml", __dir__))
    refute_match(/\bBUNDLE_VERSION\b/, workflow)
    jobs = YAML.safe_load(workflow, aliases: true).fetch("jobs")
    publisher = jobs.fetch("publish-testflight").fetch("env")
    assert_equal "${{ needs.build-apple.outputs.ios-version }}", publisher.fetch("APP_VERSION")
  end

  def test_group_confirmation_reads_the_exact_ios_build_and_reports_pending_review
    app = Object.new
    def app.get_builds(filter:, includes:, limit:)
      expected = { betaGroups: "external-group-id", "preReleaseVersion.platform" => "IOS",
                   "preReleaseVersion.version" => "2.1.3", version: "6241" }
      raise "unexpected query" unless filter == expected && includes == "buildBetaDetail" && limit == 1
      detail = Struct.new(:external_build_state).new("WAITING_FOR_BETA_REVIEW")
      [Struct.new(:build_beta_detail).new(detail)]
    end

    build = TestFlightRelease.build_for_group(app, "external-group-id", VERSION, "6241")
    assert_equal "WAITING_FOR_BETA_REVIEW", build.build_beta_detail.external_build_state
  end

  def test_external_group_assignment_precedes_the_review_submission
    lane = File.read(File.expand_path("../../../CI/fastlane/Fastfile", __dir__)).split("lane :distribute do").fetch(1)
    assign = lane.index("submit_beta_review: false")
    confirm = lane.index("TestFlightRelease.build_for_group")
    submit = lane.index("build.post_beta_app_review_submission")
    assert_operator assign, :<, confirm
    assert_operator confirm, :<, submit
    assert_includes lane, "if build.ready_for_beta_submission?"
  end

  def test_lists_only_builds_in_the_apple_review_queue
    app = Object.new
    def app.get_builds(filter:, includes:, limit:)
      raise "wrong train" unless filter == { expired: "false", "preReleaseVersion.platform" => "IOS",
                                             "preReleaseVersion.version" => "2.1.3" } && includes == "buildBetaDetail"
      build = Struct.new(:version, :build_beta_detail)
      detail = Struct.new(:external_build_state)
      [build.new("6239", detail.new("IN_BETA_REVIEW")), build.new("6241", detail.new("WAITING_FOR_BETA_REVIEW")),
       build.new("6243", detail.new("READY_FOR_BETA_SUBMISSION")), build.new("6244", nil)]
    end
    assert_equal ["6239 (IN_BETA_REVIEW)", "6241 (WAITING_FOR_BETA_REVIEW)"], TestFlightRelease.builds_in_review(app, VERSION)
  end

  def test_testing_notes
    expected = "修复判定时序\n\nCommit 0a32b19\nBuild 6241\n2026-12-01 07:00 UTC+8"
    assert_equal expected, TestFlightRelease.notes(COMMIT, "6241", now: NOW)
    merge = COMMIT.merge(message: "Merge pull request #401 from TeamMajdata/fix\n\n修复判定时序\n")
    assert_equal expected, TestFlightRelease.notes(merge, "6241", now: NOW)
    long = COMMIT.merge(message: "音" * 5000)
    notes = TestFlightRelease.notes(long, "6241", now: NOW)
    assert_equal 4000, notes.length
    assert notes.end_with?("…\n\n" + expected.split("\n\n").last)
  end
end
