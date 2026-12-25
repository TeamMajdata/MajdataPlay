require "time"

module TestFlightRelease
  def self.notes(commit, build, now: Time.now)
    timestamp = now.getlocal("+08:00").strftime("%Y-%m-%d %H:%M UTC+8")
    footer = "\n\nCommit #{commit.fetch(:commit_hash)[0, 7]}\nBuild #{build}\n#{timestamp}"
    message = commit.fetch(:message).strip
    # GitHub merge commits put the PR title underneath the generated merge subject.
    subject, body = message.split(/\n\s*\n/, 2)
    message = body if subject&.start_with?("Merge pull request #") && body && !body.empty?
    # Apple's What to Test field is limited to 4,000 characters. Always retain the build details.
    space = 4000 - footer.length
    message = message[0, space - 1].rstrip + "…" if message.length > space
    message + footer
  end

  def self.build_for_group(app, group_id, version, number)
    filters = { betaGroups: group_id, "preReleaseVersion.platform" => "IOS",
                "preReleaseVersion.version" => version, version: number }
    # Allow App Store Connect to propagate the new build/group relationship.
    6.times do |attempt|
      build = app.get_builds(filter: filters, includes: "buildBetaDetail", limit: 1).first
      return build if build&.build_beta_detail&.external_build_state
      sleep(10) if attempt < 5
    end
    raise "App Store Connect did not confirm #{version} (#{number}) in the external group"
  end

  def self.builds_in_review(app, version)
    builds = app.get_builds(filter: { expired: "false", "preReleaseVersion.platform" => "IOS",
                                      "preReleaseVersion.version" => version }, includes: "buildBetaDetail", limit: 200)
    builds.filter_map do |build|
      state = build.build_beta_detail&.external_build_state
      "#{build.version} (#{state})" if %w[WAITING_FOR_BETA_REVIEW IN_BETA_REVIEW].include?(state)
    end
  end

  def self.maintain_builds(app, version, now: Time.now)
    cutoff = now - 7 * 24 * 60 * 60
    # Spaceship follows all pages before we mutate the filtered collection.
    builds = app.get_builds(filter: { expired: "false", "preReleaseVersion.platform" => "IOS" },
                            includes: "preReleaseVersion,buildBetaDetail", limit: 200)
    failures = []
    builds.each do |build|
      if Time.iso8601(build.uploaded_date) < cutoff
        build.expire!
        puts "Expired TestFlight build #{build.version} (uploaded #{build.uploaded_date})"
      elsif build.pre_release_version&.version == version && build.uses_non_exempt_encryption.nil? &&
            build.build_beta_detail && build.missing_export_compliance?
        # Repair active builds of this release uploaded before the plist declaration shipped.
        build.update(attributes: { uses_non_exempt_encryption: false })
        puts "Applied exempt-encryption declaration to #{version} (#{build.version})"
      end
    rescue StandardError => error
      failures << "Build #{build.version}: #{error.message}"
    end
    raise failures.join("\n") unless failures.empty?
  end
end
