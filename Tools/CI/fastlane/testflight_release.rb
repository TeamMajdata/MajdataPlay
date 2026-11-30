require "time"

module TestFlightRelease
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
